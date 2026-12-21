using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

var root = Path.GetFullPath(args.FirstOrDefault() ?? ".");
if (!File.Exists(Path.Combine(root, "dotnet/Survey.Pack.proj"))) throw new ArgumentException("Run from the repository root or pass its path.");
var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
foreach (var name in new[] { "Survey.Core.Tests", "Survey.Persistence.Tests", "Survey.Api.Tests", "Survey.Ui.Tests", "Survey.Blazor.Tests" })
{
    await Run("build", "dotnet/" + name, "-p:UseSharedCompilation=false", "-m:1", "-v:quiet");
    await Run($"dotnet/{name}/bin/Debug/net10.0/{name}.dll");
}
await Run("build", "dotnet/samples/Survey.SampleHost", "-p:UseSharedCompilation=false", "-m:1", "-v:quiet");
await Smoke();
await Run("msbuild", "dotnet/Survey.Pack.proj", "-v:minimal");
var feed = Path.Combine(root, "artifacts/packages");
foreach (var name in new[] { "SurveyBuilder.Client", "SurveyBuilder.Mvc", "SurveyBuilder.Blazor" })
{
    var file = Path.Combine(feed, name + ".0.3.0-preview.2.nupkg");
    using var zip = ZipFile.OpenRead(file);
    if (zip.Entries.Any(e => e.FullName.EndsWith(".js") || e.FullName.EndsWith(".py") || e.FullName.Contains("node_modules")))
        throw new Exception("Unexpected scripting dependency in " + file);
}
var temp = Path.Combine(Path.GetTempPath(), "survey-consumers-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
// Explicit config avoids machine-level sources and the SDK quirk that resolves a URL --source
// relative to a preceding local --source.
var nugetConfig = Path.Combine(temp, "NuGet.Config");
File.WriteAllText(nugetConfig, $"""
    <?xml version="1.0" encoding="utf-8"?>
    <configuration>
      <packageSources>
        <clear />
        <add key="survey-local" value="{System.Security.SecurityElement.Escape(feed)}" />
        <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
      </packageSources>
    </configuration>
    """);
try
{
    foreach (var name in new[] { "PackageConsumer", "UiPackageConsumer", "WasmPackageConsumer" })
    {
        var source = Path.Combine(root, "dotnet/samples", name); var target = Path.Combine(temp, name);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(x => x is "bin" or "obj")) continue;
            var destination = Path.Combine(target, relative); Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination);
        }
        await Run("restore", target, "--packages", Path.Combine(temp, "packages"), "--configfile", nugetConfig);
        await Run("publish", target, "--no-restore", "-p:WasmBuildNative=false", "-p:UseSharedCompilation=false", "-m:1", "-o", Path.Combine(root, "artifacts/published", name), "-v:quiet");
        if (name == "PackageConsumer") await Run(Path.Combine(root, "artifacts/published", name, name + ".dll"));
    }
}
finally { Directory.Delete(temp, true); }
Console.WriteLine("PASS .NET-only: unit/integration tests, real HTTP X/Y isolation, packages and clean MVC/Blazor/WASM consumers");

async Task Run(params string[] arguments)
{
    var info = new ProcessStartInfo(dotnet) { WorkingDirectory = root, UseShellExecute = false };
    foreach (var argument in arguments) info.ArgumentList.Add(argument);
    using var process = Process.Start(info) ?? throw new Exception("Cannot start dotnet.");
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    try { await process.WaitForExitAsync(timeout.Token); }
    catch { process.Kill(true); throw; }
    if (process.ExitCode != 0) throw new Exception("dotnet failed: " + string.Join(' ', arguments));
}
async Task Smoke()
{
    var info = new ProcessStartInfo(dotnet) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
    info.ArgumentList.Add("dotnet/samples/Survey.SampleHost/bin/Debug/net10.0/Survey.SampleHost.dll");
    info.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
    using var process = Process.Start(info)!;
    var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
    using var x = new HttpClient(new HttpClientHandler { CookieContainer = new(), UseProxy = false }) { BaseAddress = new("http://127.0.0.1:5091"), Timeout = TimeSpan.FromSeconds(10) };
    using var y = new HttpClient(new HttpClientHandler { CookieContainer = new(), UseProxy = false }) { BaseAddress = new("http://127.0.0.1:5092"), Timeout = TimeSpan.FromSeconds(10) };
    try
    {
        var deadline = DateTime.UtcNow.AddSeconds(40);
        while (true)
        {
            try { (await x.GetAsync("/sample/sign-in")).EnsureSuccessStatusCode(); break; }
            catch (HttpRequestException) { if (process.HasExited || DateTime.UtcNow >= deadline) throw; await Task.Delay(200); }
        }
        (await y.GetAsync("/sample/sign-in")).EnsureSuccessStatusCode();
        var page = await x.GetStringAsync("/survey-builder/edit");
        if (page.Contains("<script")) throw new Exception("MVC editor must work without JavaScript.");
        var token = WebUtility.HtmlDecode(Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
        if (token.Length == 0) throw new Exception("No antiforgery token.");
        var fields = new Dictionary<string,string> { ["__RequestVerificationToken"] = token, ["Title"] = "Native HTTP survey", ["command"] = "publish",
            ["Fields[0].Key"] = "answer", ["Fields[0].Label"] = "Cevap", ["Fields[0].Type"] = "textfield", ["Fields[0].Required"] = "true" };
        using var published = await x.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
        published.EnsureSuccessStatusCode();
        var id = published.RequestMessage!.RequestUri!.Segments.Last();
        if (!Guid.TryParse(id, out _)) throw new Exception("Native HTML create/publish did not redirect to saved survey.");
        using var version = JsonDocument.Parse(await x.GetStringAsync("/sample/api/surveys/" + id));
        var versionId = version.RootElement.GetProperty("id").GetGuid();
        var editorPath = $"/survey-builder/{id}/versions/{versionId}/rules";
        var editor = await x.GetStringAsync(editorPath);
        if (!editor.Contains("id=\"rule-code\"") || !editor.Contains("actionName") || !editor.Contains("Salt okunur"))
            throw new Exception("Published developer editor did not render.");
        (await x.GetAsync("/_framework/blazor.server.js")).EnsureSuccessStatusCode();
        (await x.GetAsync("/_content/SurveyBuilder.Mvc/rules.css")).EnsureSuccessStatusCode();
        if ((await y.GetAsync(editorPath)).StatusCode != HttpStatusCode.NotFound) throw new Exception("Rule source exposed across apps.");
        var route = $"/survey-response/{id}/versions/{versionId}";
        var payload = new { answers = new { answer = "Native C#" } };
        if ((await x.PostAsJsonAsync(route, payload)).StatusCode != HttpStatusCode.BadRequest) throw new Exception("Missing CSRF accepted.");
        x.DefaultRequestHeaders.Add("RequestVerificationToken", token);
        using var first = await x.PostAsJsonAsync(route, payload); first.EnsureSuccessStatusCode();
        var receipt = await first.Content.ReadAsStringAsync();
        using var retry = await x.PostAsJsonAsync(route, payload); retry.EnsureSuccessStatusCode();
        if (receipt != await retry.Content.ReadAsStringAsync()) throw new Exception("Duplicate response was not idempotent.");
        if ((await y.GetAsync("/sample/api/surveys/" + id)).StatusCode != HttpStatusCode.NotFound) throw new Exception("X survey visible in Y.");
        (await x.GetAsync($"/survey-builder/report/{id}/{versionId}")).EnsureSuccessStatusCode();
        var respondent = await x.GetStringAsync("/respond/" + id);
        if (!respondent.Contains("<fieldset disabled") || !respondent.Contains("aria-busy=\"true\""))
            throw new Exception("Prerendered form accepts input before Blazor can handle it.");
        Console.WriteLine("PASS real HTTP: native HTML publish, JWT API, BFF answers, CSRF, retry, reporting and X/Y isolation");
    }
    catch { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); Console.Error.WriteLine((await output) + (await errors)); throw; }
    finally { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); }
}
