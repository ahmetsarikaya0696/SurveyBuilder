using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

var root = Path.GetFullPath(args.FirstOrDefault() ?? ".");
if (!File.Exists(Path.Combine(root, "dotnet/Survey.Pack.proj"))) throw new ArgumentException("Run from the repository root or pass its path.");
var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
foreach (var name in new[] { "Survey.Core.Tests", "Survey.Excel.Tests", "Survey.Persistence.Tests", "Survey.Api.Tests", "Survey.Ui.Tests", "Survey.Blazor.Tests" })
{
    await Run("build", "dotnet/" + name, "-p:UseSharedCompilation=false", "-m:1", "-v:quiet");
    await Run($"dotnet/{name}/bin/Debug/net10.0/{name}.dll");
}
await Run("build", "dotnet/samples/Survey.SampleHost", "-p:UseSharedCompilation=false", "-m:1", "-v:quiet");
await Smoke();
await Run("msbuild", "dotnet/Survey.Pack.proj", "-m:1", "-v:minimal");
var feed = Path.Combine(root, "artifacts/packages");
foreach (var name in new[] { "SurveyBuilder.Client", "SurveyBuilder.Mvc", "SurveyBuilder.Blazor", "SurveyBuilder.Api", "SurveyBuilder.Excel", "SurveyBuilder.Hosting" })
{
    var file = Path.Combine(feed, name + ".0.4.0-preview.4.nupkg");
    using var zip = ZipFile.OpenRead(file);
    if (zip.Entries.Any(e => e.FullName.EndsWith(".js") || e.FullName.EndsWith(".py") || e.FullName.Contains("node_modules")))
        throw new Exception("Unexpected scripting dependency in " + file);
    using var manifest = zip.GetEntry(name + ".nuspec")!.Open();
    var dependencies = XDocument.Load(manifest).Descendants().Where(x => x.Name.LocalName == "dependency")
        .Select(x => (string)x.Attribute("id")!).ToHashSet(StringComparer.OrdinalIgnoreCase);
    if (dependencies.Contains("ClosedXML") != (name == "SurveyBuilder.Excel") ||
        dependencies.Contains("SurveyBuilder.Excel"))
        throw new Exception("Excel must be an opt-in dependency: " + name);
    if (name is "SurveyBuilder.Client" or "SurveyBuilder.Blazor" or "SurveyBuilder.Mvc" or "SurveyBuilder.Excel")
    {
        if (dependencies.Any(d => d.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
                || d is "SurveyBuilder.Api" or "SurveyBuilder.Hosting" or "MudBlazor" or "SurveyBuilder.Blazor" or "SurveyBuilder.Mvc"))
            throw new Exception("Unexpected server or UI dependency: " + name);
    }
}
var temp = Path.Combine(Path.GetTempPath(), "survey-consumers-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    foreach (var name in new[] { "HostingChecks", "RouteChecks", "PolicyHost", "ApiPackageConsumer", "PackageConsumer", "UiPackageConsumer", "WasmPackageConsumer" })
    {
        var source = Path.Combine(root, "dotnet/samples", name); var target = Path.Combine(temp, name);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(x => x is "bin" or "obj")) continue;
            var destination = Path.Combine(target, relative); Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination);
        }
        await Run("restore", target, "-m:1", "--packages", Path.Combine(temp, "packages"),
            "--source", feed, "--source", "https://api.nuget.org/v3/index.json");
        await Run("publish", target, "--no-restore", "-p:WasmBuildNative=false", "-p:UseSharedCompilation=false", "-m:1", "-o", Path.Combine(root, "artifacts/published", name), "-v:quiet");
        if (name is "PackageConsumer" or "ApiPackageConsumer" or "PolicyHost" or "RouteChecks" or "HostingChecks") await Run(Path.Combine(root, "artifacts/published", name, name + ".dll"));
    }
}
finally { Directory.Delete(temp, true); }
Console.WriteLine("PASS .NET-only: unit/integration tests, real HTTP X/Y isolation, packages and clean API/MVC/Blazor/WASM consumers");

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
        await VerifyExcel(x, token);
        var fields = new Dictionary<string,string> { ["__RequestVerificationToken"] = token, ["Title"] = "Native HTTP survey", ["command"] = "publish",
            ["Fields[0].Key"] = "answer", ["Fields[0].Label"] = "Cevap", ["Fields[0].Type"] = "textfield", ["Fields[0].Required"] = "true" };
        using var published = await x.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
        published.EnsureSuccessStatusCode();
        var id = published.RequestMessage!.RequestUri!.Segments.Last();
        if (!Guid.TryParse(id, out _)) throw new Exception("Native HTML create/publish did not redirect to saved survey.");
        var publishedEditor = await published.Content.ReadAsStringAsync();
        var selected = Regex.Match(publishedEditor, "name=\"VersionId\" value=\"([^\"]+)\"").Groups[1].Value;
        if (!Guid.TryParse(selected, out var selectedVersion)) throw new Exception("Missing version in editor.");
        var assignments = $"/survey-builder/{id}/versions/{selectedVersion}/assignments";
        using var grant = await x.PostAsync(assignments, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["target"] = "user", ["recipient"] = "sample-user"
        }));
        grant.EnsureSuccessStatusCode();
        var grants = await grant.Content.ReadAsStringAsync();
        var revoke = Regex.Match(grants, "action=\"([^\"]+/revoke)\"").Groups[1].Value;
        if (!revoke.StartsWith(assignments + "/", StringComparison.OrdinalIgnoreCase)) throw new Exception("Assignment missing.");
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
        if (!Regex.IsMatch(respondent, @"<fieldset\b[^>]*\sdisabled(?:\s|=|>)", RegexOptions.IgnoreCase) || !respondent.Contains("aria-busy=\"true\""))
            throw new Exception("Prerendered form accepts input before Blazor can handle it.");
        (await x.GetAsync(route + "/mine")).EnsureSuccessStatusCode();
        using var revoked = await x.PostAsync(revoke, new FormUrlEncodedContent(Array.Empty<KeyValuePair<string, string>>()));
        revoked.EnsureSuccessStatusCode();
        if ((await x.GetAsync(route + "/mine")).StatusCode != HttpStatusCode.NotFound)
            throw new Exception("Revoked assignment still permits readback.");
        Console.WriteLine("PASS real HTTP: native HTML publish, assignment, JWT API, BFF answers, CSRF, retry, reporting, revocation and X/Y isolation");
    }
    catch { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); Console.Error.WriteLine((await output) + (await errors)); throw; }
    finally { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); }
}

static async Task VerifyExcel(HttpClient http, string antiforgery)
{
    const string path = "/survey-builder/excel/";
    var workbook = await http.GetByteArrayAsync(path + "template");
    using var content = new MultipartFormDataContent();
    content.Add(new StringContent(antiforgery), "__RequestVerificationToken");
    content.Add(new ByteArrayContent(workbook), "workbook", "example.xlsx");
    using var response = await http.PostAsync(path + "preview", content);
    response.EnsureSuccessStatusCode();
    var html = await response.Content.ReadAsStringAsync();
    var ticket = WebUtility.HtmlDecode(Regex.Match(html, "name=\"ticket\" value=\"([^\"]+)\"").Groups[1].Value);
    if (ticket.Length == 0) throw new Exception("Missing Excel preview ticket.");
    Task<HttpResponseMessage> Confirm(string value) => http.PostAsync(path + "confirm",
        new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = antiforgery, ["ticket"] = value }));
    using var altered = await Confirm("invalid" + ticket);
    if (altered.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Invalid preview accepted.");
    using var result = await Confirm(ticket);
    result.EnsureSuccessStatusCode();
    var id = result.RequestMessage!.RequestUri!.Segments.Last();
    var editor = await result.Content.ReadAsStringAsync();
    var version = Regex.Match(editor, "name=\"VersionId\" value=\"([^\"]+)\"").Groups[1].Value;
    if (!Guid.TryParse(id, out _) || !Guid.TryParse(version, out _)) throw new Exception("No draft after Excel confirmation.");
    if (!editor.Contains("name=\"Fields[1].ExclusiveValue\" value=\"none\"") ||
        !editor.Contains("name=\"Fields[1].MaxSelections\" value=\"2\"") ||
        !WebUtility.HtmlDecode(editor).Contains("Son hizmet deneyiminizi düşünün."))
        throw new Exception("Excel confirmation lost checkbox constraints or question help.");
    using var export = await http.GetAsync(path + id + "/" + version);
    export.EnsureSuccessStatusCode();
    using var zip = new ZipArchive(await export.Content.ReadAsStreamAsync());
    if (zip.GetEntry("xl/workbook.xml") == null) throw new Exception("Missing workbook.");
    Console.WriteLine("PASS real HTTP Excel template, preview, protected confirmation, draft and export");
}
