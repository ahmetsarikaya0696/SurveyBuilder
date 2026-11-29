using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Survey.Core;

namespace Survey.Api.Validation;

/// <summary>Editör kodu yalnızca ağsız, geçici işçiye gönderilir. Çalışan API'nin belleğinde yüklenmez.</summary>
internal sealed class ContainerRuleRunner : IRuleRunner
{
    private const string Image = "survey-rule-worker:1";
    private const int MaximumReply = 2 * 1024 * 1024;
    private readonly SemaphoreSlim slots = new(4);

    public async Task<RuleOutput> RunAsync(RuleJob job, CancellationToken cancellationToken)
    {
        if (!await slots.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
            throw new RuleRunnerUnavailableException();
        var name = "survey-rule-" + Guid.NewGuid().ToString("N");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var process = Docker("run", "--rm", "--interactive", "--name", name, "--pull=never",
            "--network=none", "--user=1654:1654", "--read-only", "--cap-drop=ALL", "--security-opt=no-new-privileges",
            "--memory=512m", "--memory-swap=512m", "--cpus=1", "--pids-limit=64", "--ulimit", "nofile=512:512",
            "--log-driver=none", "--tmpfs", "/tmp:rw,noexec,nosuid,nodev,size=16m,mode=1777",
            "--entrypoint=/usr/bin/timeout", Image, "--signal=KILL", "9s", "dotnet", "/worker/Survey.RuleWorker.dll");
        bool started = false, finished = false;
        try
        {
            process.Start();
            started = true;
            var token = deadline.Token;
            // stderr yalnızca boşaltılır, hata ayrıntıları API'ye veya günlüklere taşınmaz.
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            var stdout = ReadBoundedAsync(process.StandardOutput.BaseStream, token);
            await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, job, cancellationToken: token);
            process.StandardInput.Close();
            var payload = await stdout;
            await Task.WhenAll(stderr, process.WaitForExitAsync(token));
            finished = process.ExitCode == 0;
            if (!finished) throw new RuleRunnerUnavailableException();
            var result = JsonSerializer.Deserialize<RuleOutput>(payload);
            if (result?.Diagnostics is null || result.Issues is null || result.Diagnostics.Length > 60 || result.Issues.Length > 50 ||
                result.Diagnostics.Any(d => d is null || d.Message is null || d.Code is null) ||
                result.Issues.Any(i => i is null || i.Message is null || i.Field is null))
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
            try
            {
                if (started && !finished)
                {
                    Stop(process);
                    await RemoveAsync(name);
                }
            }
            finally { slots.Release(); }
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + count > MaximumReply) throw new InvalidDataException();
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private static Process Docker(params string[] args)
    {
        var info = new ProcessStartInfo("docker")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return new Process { StartInfo = info };
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process.HasExited) { }
    }

    private static async Task RemoveAsync(string name)
    {
        // --rm ve işçinin kendi süre sınırı, API yeniden başlasa bile devrededir.
        using var cleanup = Docker("rm", "--force", name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { cleanup.Start(); await cleanup.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { Stop(cleanup); }
        catch (Win32Exception) { }
    }
}
