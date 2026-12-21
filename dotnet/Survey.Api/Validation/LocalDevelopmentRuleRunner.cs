using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Survey.Core;

namespace Survey.Api.Validation;

/// <summary>
/// Explicitly opted-in local developer runner. NOT a sandbox: never use for untrusted source
/// or outside Development. Production remains fail-closed on the isolated container runner.
/// </summary>
internal sealed class LocalDevelopmentRuleRunner(IConfiguration configuration) : IRuleRunner
{
    private readonly SemaphoreSlim slots = new(2);
    private const int MaxReplyBytes = 2 * 1024 * 1024;

    public async Task<RuleOutput> RunAsync(RuleJob job, CancellationToken cancellationToken)
    {
        if (!await slots.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
            throw new RuleRunnerUnavailableException();
        try
        {
            var worker = configuration["Survey:LocalWorkerPath"];
            if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker)
                || !string.Equals(Path.GetExtension(worker), ".dll", StringComparison.OrdinalIgnoreCase))
                throw new RuleRunnerUnavailableException();

            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(worker)!
            };
            start.ArgumentList.Add(worker);
            start.Environment["DOTNET_EnableDiagnostics"] = "0";
            using var process = new Process { StartInfo = start };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                if (!process.Start()) throw new RuleRunnerUnavailableException();
                var token = deadline.Token;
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
                    result.Diagnostics.Any(x => x is null || x.Code is null || x.Message is null) ||
                    result.Issues.Any(x => x is null || x.Field is null || x.Message is null))
                    throw new RuleRunnerUnavailableException();
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception e) when (e is OperationCanceledException or Win32Exception or IOException
                or JsonException or InvalidDataException)
            {
                throw new RuleRunnerUnavailableException();
            }
            finally
            {
                if (process.StartInfo is not null)
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                }
            }
        }
        finally { slots.Release(); }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + count > MaxReplyBytes) throw new InvalidDataException();
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }
}
