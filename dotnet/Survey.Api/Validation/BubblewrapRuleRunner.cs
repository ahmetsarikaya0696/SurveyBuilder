using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Survey.Core;

namespace Survey.Api.Validation;

/// <summary>
/// Linux-only opt-in Bubblewrap backend. The administrator provisions a dedicated,
/// immutable root filesystem containing /usr/bin/dotnet and /worker/Survey.RuleWorker.dll.
/// No host paths are bound. This is not an in-process sandbox.
/// </summary>
internal sealed class BubblewrapRuleRunner(IConfiguration configuration) : IRuleRunner
{
    private const int MaxReply = 2 * 1024 * 1024;
    private readonly SemaphoreSlim slots = new(2);

    public async Task<RuleOutput> RunAsync(RuleJob job, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux()) throw new RuleRunnerUnavailableException();
        // This backend is not hardened until the deployment provides resource control.
        // Explicitly require an operator acknowledgement; never silently select it.
        if (!string.Equals(configuration["Survey:Sandbox:EnableExperimental"], "true", StringComparison.OrdinalIgnoreCase))
            throw new RuleRunnerUnavailableException();
        var root = configuration["Survey:Sandbox:Rootfs"];
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) ||
            !Directory.Exists(root) || !File.Exists(Path.Combine(root, "worker/Survey.RuleWorker.dll")) ||
            !File.Exists(Path.Combine(root, "usr/bin/dotnet")) ||
            (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new RuleRunnerUnavailableException();

        if (!await slots.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
            throw new RuleRunnerUnavailableException();
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            // systemd-run enforces cgroup v2 limits before starting the sandbox.
            var scope = configuration["Survey:Sandbox:SystemdSlice"];
            if (string.IsNullOrWhiteSpace(scope) ||
                !System.Text.RegularExpressions.Regex.IsMatch(scope, @"^[a-zA-Z0-9_.-]+[.]slice$"))
                throw new RuleRunnerUnavailableException();
            var start = new ProcessStartInfo("systemd-run")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            // New user, mount, pid, ipc, uts and network namespaces. No host filesystem binds.
            // No writes except private /tmp; fail closed if user namespaces are unavailable.
            foreach (var arg in new[]
            {
                "--user", "--scope", "--quiet", "--collect",
                "--slice", scope,
                "--property=MemoryMax=512M",
                "--property=MemorySwapMax=0",
                "--property=TasksMax=64",
                "--property=CPUQuota=100%",
                "--property=NoNewPrivileges=yes",
                "--", "bwrap",
                "--unshare-all", "--die-with-parent", "--new-session",
                "--clearenv", "--setenv", "PATH", "/usr/bin",
                "--setenv", "HOME", "/tmp",
                "--setenv", "DOTNET_EnableDiagnostics", "0",
                "--setenv", "DOTNET_CLI_HOME", "/tmp",
                "--ro-bind", root, "/", "--proc", "/proc", "--dev", "/dev",
                "--tmpfs", "/tmp", "--chdir", "/worker",
                "--uid", "65534", "--gid", "65534",
                "--", "/usr/bin/dotnet", "/worker/Survey.RuleWorker.dll"
            }) start.ArgumentList.Add(arg);
            using var process = new Process { StartInfo = start };
            try
            {
                if (!process.Start()) throw new RuleRunnerUnavailableException();
                var token = deadline.Token;
                // A scope launch must not silently bypass resource controls.
                // Verify the target worker only through its bounded protocol.
                var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
                var stdout = ReadBoundedAsync(process.StandardOutput.BaseStream, token);
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, job, cancellationToken: token);
                process.StandardInput.Close();
                var payload = await stdout;
                await Task.WhenAll(stderr, process.WaitForExitAsync(token));
                if (process.ExitCode != 0) throw new RuleRunnerUnavailableException();
                var result = JsonSerializer.Deserialize<RuleOutput>(payload);
                if (result?.Diagnostics is null || result.Issues is null ||
                    result.Diagnostics.Length > 60 || result.Issues.Length > 50 ||
                    result.Diagnostics.Any(d => d is null || d.Code is null || d.Message is null) ||
                    result.Issues.Any(i => i is null || i.Field is null || i.Message is null))
                    throw new RuleRunnerUnavailableException();
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception e) when (e is OperationCanceledException or Win32Exception or IOException or JsonException or InvalidDataException)
            {
                throw new RuleRunnerUnavailableException();
            }
            finally
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
        finally { slots.Release(); }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) != 0)
        {
            if (output.Length + n > MaxReply) throw new InvalidDataException();
            output.Write(buffer, 0, n);
        }
        return output.ToArray();
    }
}
