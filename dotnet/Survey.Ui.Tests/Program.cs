using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.TestHost;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc;
using SurveyBuilder.Mvc.Models;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.WebHost.UseTestServer();
builder.WebHost.UseStaticWebAssets();
builder.Logging.ClearProviders();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
builder.Configuration["Survey:BaseAddress"] = "https://central.invalid/";
builder.Services.AddSurveyIntegration(builder.Configuration);
var backend = new CentralStub();
builder.Services.AddSurveyClient(new Uri("https://central.invalid/")).ConfigurePrimaryHttpMessageHandler(() => backend);
await using var app = builder.Build();
app.UseStaticFiles(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
// Only the test host exposes a test login. Production identity stays with the consuming application.
app.MapGet("/test-login", async (HttpContext context) =>
{
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "manager"), new Claim(ClaimTypes.Role, "SurveyAdministrator")], CookieAuthenticationDefaults.AuthenticationScheme);
    if (context.Request.Query["developer"] == "1") identity.AddClaim(new Claim(ClaimTypes.Role, "SurveyDeveloper"));
    var properties = new AuthenticationProperties();
    properties.StoreTokens([new() { Name = "access_token", Value = TestTokenProvider.Token }, new() { Name = "expires_at", Value = DateTimeOffset.UtcNow.AddMinutes(context.Request.Query["expired"] == "1" ? -1 : 5).ToString("O") }]);
    await context.SignInAsync(new ClaimsPrincipal(identity), properties);
    return Results.Ok();
});
app.MapGet("/test-platform-login", async (HttpContext context) =>
{
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, "SurveyPlatformAdministrator")], CookieAuthenticationDefaults.AuthenticationScheme);
    var properties = new AuthenticationProperties();
    properties.StoreTokens([new() { Name = "access_token", Value = TestTokenProvider.Token }, new() { Name = "expires_at", Value = DateTimeOffset.UtcNow.AddMinutes(context.Request.Query["expired"] == "1" ? -1 : 5).ToString("O") }]);
    await context.SignInAsync(new ClaimsPrincipal(identity), properties);
    return Results.Ok();
});
app.MapGet("/test-token", async (ISurveyAccessTokenProvider provider) =>
{
    try { await provider.GetAccessTokenAsync(default); return Results.Ok(); }
    catch (InvalidOperationException) { return Results.Unauthorized(); }
}).RequireAuthorization();
await app.StartAsync();
using var http = app.GetTestClient();
var count = 0;
await Run("management UI requires authentication", async () =>
{
    var response = await http.GetAsync("/survey-builder");
    Equal(HttpStatusCode.Redirect, response.StatusCode);
});
var login = await http.GetAsync("/test-login");
var cookies = login.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0]).ToList();
http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies));
string antiforgery = "";
await Run("compiled editor view renders without exposing central token", async () =>
{
    var response = await http.GetAsync("/survey-builder/edit");
    Equal(HttpStatusCode.OK, response.StatusCode);
    var html = await response.Content.ReadAsStringAsync();
    if (html.Contains(TestTokenProvider.Token) || !html.Contains("survey-editor")) throw new Exception("Unsafe or missing editor.");
    antiforgery = WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
    if (antiforgery.Length == 0) throw new Exception("Antiforgery token was not rendered.");
    cookies.AddRange(response.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0]));
    http.DefaultRequestHeaders.Remove("Cookie"); http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies));
});
var save = new { title = "Test", schema = new { display = "form", components = Array.Empty<object>() } };
await Run("missing antiforgery token rejects writes before central API is called", async () =>
{
    var response = await http.PostAsJsonAsync("/survey-builder/save", save);
    Equal(HttpStatusCode.BadRequest, response.StatusCode);
    Equal(0, backend.Writes);
});
await Run("valid antiforgery delegates using server-side bearer token", async () =>
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "/survey-builder/save") { Content = JsonContent.Create(save) };
    request.Headers.Add("RequestVerificationToken", antiforgery);
    var response = await http.SendAsync(request);
    Equal(HttpStatusCode.OK, response.StatusCode);
    Equal(1, backend.Writes);
});
await Run("management pages reach the 26th survey and stop at the last page", async () =>
{
    var first = WebUtility.HtmlDecode(await http.GetStringAsync("/survey-builder"));
    if (!first.Contains("?skip=25") || first.Contains("Survey 26")) throw new Exception("First page incorrect.");
    var last = WebUtility.HtmlDecode(await http.GetStringAsync("/survey-builder?skip=25"));
    if (!last.Contains("Survey 26") || !last.Contains("?skip=0") || last.Contains("?skip=50"))
        throw new Exception("Last page incorrect.");
    Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/survey-builder?skip=-1")).StatusCode);
});
await Run("management preserves API failures instead of an unhandled exception", async () =>
{
    Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/survey-builder/edit/{Guid.Empty}")).StatusCode);
    Equal(HttpStatusCode.BadRequest, (await http.GetAsync($"/survey-builder/report/{Guid.NewGuid()}/{Guid.NewGuid()}?skip=-1")).StatusCode);
});
await Run("a null central response returns 502 and keeps the submitted draft recoverable", async () =>
{
    var fields = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery, ["Id"] = backend.InvalidSurveyId.ToString(),
        ["Title"] = "Still here", ["command"] = "save", ["Fields[0].Key"] = "feedback"
    };
    var response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    Equal(HttpStatusCode.BadGateway, response.StatusCode);
    var html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("Still here") || !html.Contains("feedback")) throw new Exception("Draft was lost.");
});
await Run("published versions are read-only and close targets the live version while a draft exists", async () =>
{
    var survey = backend.ManagedSurvey;
    var current = survey.Versions.First();
    var route = $"/survey-builder/edit/{survey.Id}";
    var published = await http.GetStringAsync(route);
    if (published.Contains("value=\"save\"") || !published.Contains("value=\"revision\""))
        throw new Exception("Published editor offered invalid lifecycle commands.");
    var draft = current with { Id = Guid.NewGuid(), Number = 2, Status = SurveyStatus.Draft, PublishedAt = null };
    backend.ManagedSurvey = survey with { Versions = [current, draft] };
    var fields = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery, ["Id"] = survey.Id.ToString(),
        ["Revision"] = survey.Revision.ToString(), ["VersionId"] = draft.Id.ToString(),
        ["Title"] = "Unsaved change", ["command"] = "add"
    };
    var html = await (await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields))).Content.ReadAsStringAsync();
    if (!html.Contains(current.Id.ToString()) || !html.Contains("value=\"close\"") || html.Contains("value=\"revision\""))
        throw new Exception("Version history or lifecycle commands lost on post.");
    fields["command"] = "close";
    var close = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    Equal(HttpStatusCode.OK, close.StatusCode);
    Equal(current.Id, backend.ClosedVersion);
    var result = await close.Content.ReadAsStringAsync();
    if (!result.Contains("Unsaved change") || result.Contains("value=\"close\"")) throw new Exception("Close discarded open draft.");
});
await Run("moving a group also moves its children and does not lose siblings", async () =>
{
    var fields = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery, ["command"] = "down:0", ["Title"] = "Order",
        ["Fields[0].Type"] = "container", ["Fields[0].Key"] = "group",
        ["Fields[1].Key"] = "inside", ["Fields[1].Parent"] = "group",
        ["Fields[2].Key"] = "outside"
    };
    var result = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    result.EnsureSuccessStatusCode();
    var html = await result.Content.ReadAsStringAsync();
    if (!html.Contains("Fields[0].Key\" value=\"outside") || !html.Contains("Fields[1].Key\" value=\"group") ||
        !html.Contains("Fields[2].Key\" value=\"inside")) throw new Exception("Group was split during reorder.");
});
await Run("malformed host JSON never reaches the central service", async () =>
{
    var before = backend.Writes;
    foreach (var route in new[] { "/survey-builder/save", "/survey-builder/publish", $"/survey-response/{Guid.NewGuid()}/versions/{Guid.NewGuid()}" })
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route)
            { Content = new StringContent("{broken", System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Add("RequestVerificationToken", antiforgery);
        Equal(HttpStatusCode.BadRequest, (await http.SendAsync(request)).StatusCode);
    }
    Equal(before, backend.Writes);
});
await Run("field removal preserves a second unsaved field with the same key", () =>
{
    var editor = new SurveyEditor { Fields = [new() { Key = "same" }, new() { Key = "same", Label = "Keep" }] };
    editor.Remove(0);
    Equal("Keep", editor.Fields.Single().Label);
    return Task.CompletedTask;
});
await Run("native editor has no script dependency and accepts HTML form posts", async () =>
{
    var response = await http.GetAsync("/survey-builder/edit");
    var html = await response.Content.ReadAsStringAsync();
    if (html.Contains("<script") || html.Contains("formio")) throw new Exception("Editor still depends on JavaScript.");
    var fields = new Dictionary<string,string> { ["__RequestVerificationToken"] = antiforgery, ["Title"] = "Native", ["command"] = "template" };
    response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    Equal(HttpStatusCode.OK, response.StatusCode);
    html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("Fields[1].When") || !html.Contains("service") ||
        !html.Contains("type=\"checkbox\" name=\"Fields[0].HideLabel\"")) throw new Exception("C# template or label control missing.");
    fields["command"] = "save";
    fields["Fields[0].Key"] = "name"; fields["Fields[0].Label"] = "Ad"; fields["Fields[0].Type"] = "textfield";
    response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    Equal(HttpStatusCode.Redirect, response.StatusCode);
    fields.Remove("__RequestVerificationToken");
    Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields))).StatusCode);
});
await Run("report renders untrusted answers as text and exports through server token", async () =>
{
    var path = $"/survey-builder/report/{Guid.NewGuid()}/{Guid.NewGuid()}";
    var response = await http.GetAsync(path);
    Equal(HttpStatusCode.OK, response.StatusCode);
    var html = await response.Content.ReadAsStringAsync();
    if (html.Contains("<script>attack</script>") || !html.Contains("&lt;script&gt;")) throw new Exception("Unsafe response rendering.");
    Equal(HttpStatusCode.OK, (await http.GetAsync(path + "/csv")).StatusCode);
});
await Run("WebAssembly BFF uses cookies and antiforgery without browser bearer tokens", async () =>
{
    var id = Guid.NewGuid(); var version = Guid.NewGuid();
    var response = await http.PostAsJsonAsync($"/survey-response/{id}/versions/{version}", new { answers = new { } });
    Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var bff = new SurveyBffClient(http);
    Equal(SurveyStatus.Published, (await bff.GetPublishedAsync(id)).Status);
    var input = new SaveSurveyStep(null, 0, 1, JsonSerializer.SerializeToElement(new { }));
    Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/survey-response/{id}/versions/{version}/progress", input)).StatusCode);
    Equal(version, (await bff.GetProgressAsync(id, version)).VersionId);
    var progress = await bff.SaveStepAsync(id, version, input);
    if (progress.Revision == null) throw new Exception("Draft revision missing.");
    var receipt = await bff.SubmitDraftAsync(id, version, input.Answers, progress.Revision);
    if (receipt.Id == Guid.Empty) throw new Exception("Missing receipt.");
    var csrf = await http.GetStringAsync("/survey-response/csrf");
    if (csrf.Contains(TestTokenProvider.Token)) throw new Exception("Bearer token leaked through BFF.");
});
await Run("named steps and declarative rules survive an editor round trip", () =>
{
    var editor = new SurveyEditor
    {
        Steps = [new() { Key = "intro", Title = "Kapsam" }, new() { Key = "details", Title = "Ayrıntılar" }],
        Fields = [
            new() { Key = "opt", Type = "radio", Required = true },
            new() { Key = "start", Type = "date", Min = "2026-01-01" },
            new() { Key = "end", Type = "date", Step = 1, CompareField = "start", CompareOperator = "gte" },
            new() { Key = "value", Type = "number", Step = 1, Min = "0.5", Max = "10" },
            new() { Key = "reference", Step = 1, RequiredWhen = "opt", RequiredValue = "yes", Regex = "^[A-Z]+$" },
            new() { Key = "upload", Type = "file", Step = 1, MaxSizeBytes = 1800, AllowedExtensions = ".jpg,.pdf" }
        ]
    };
    var schema = editor.Schema();
    var version = new SurveyVersion(Guid.NewGuid(), 1, editor.Title, schema, SurveyStatus.Draft, null);
    var restored = SurveyEditor.From(new SurveyDetails(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), [version]));
    Equal(true, JsonElement.DeepEquals(schema, restored.Schema()));
    Equal(1, restored.Fields[^1].Step);
    restored.Steps.Add(new() { Key = "empty", Title = "Empty" });
    try { restored.Schema(); throw new Exception("Empty step accepted."); } catch (ArgumentException) { }
    return Task.CompletedTask;
});
await Run("choice rules and question help survive editing and appear in the respondent preview", async () =>
{
    const string help = "Son 12 ayı düşünün & size uyanları işaretleyin.";
    var editor = new SurveyEditor { Fields = [new() {
        Key = "services", Type = "selectboxes", Label = "Hizmetler", Help = help,
        Choices = "a|A\nb|B\nc|C\nnone|Hiçbiri", MinSelections = 2, MaxSelections = 3, ExclusiveValue = "none"
    }] };
    var schema = editor.Schema();
    var field = schema.GetProperty("components")[0];
    Equal(help, field.GetProperty("help").GetString());
    var rules = field.GetProperty("validate");
    Equal(2, rules.GetProperty("minSelections").GetInt32());
    Equal(3, rules.GetProperty("maxSelections").GetInt32());
    Equal("none", rules.GetProperty("exclusiveValue").GetString());
    var version = new SurveyVersion(Guid.NewGuid(), 1, editor.Title, schema, SurveyStatus.Draft, null);
    var restored = SurveyEditor.From(new SurveyDetails(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), [version]));
    Equal(true, JsonElement.DeepEquals(schema, restored.Schema()));

    var form = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery, ["Title"] = editor.Title, ["command"] = "preview",
        ["Fields[0].Type"] = "selectboxes", ["Fields[0].Key"] = "services", ["Fields[0].Label"] = "Hizmetler",
        ["Fields[0].Choices"] = editor.Fields[0].Choices!, ["Fields[0].Help"] = help,
        ["Fields[0].MinSelections"] = "2", ["Fields[0].MaxSelections"] = "3", ["Fields[0].ExclusiveValue"] = "none"
    };
    using var response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(form));
    response.EnsureSuccessStatusCode();
    var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    var preview = html.Split("<section aria-label=\"Önizleme\">").Last();
    if (!preview.Contains(help) || !preview.Contains(SurveyAnswers.SelectionHint(2, 3, "Hiçbiri")) ||
        !html.Contains("Fields[0].ExclusiveValue\" value=\"none\"") ||
        !html.Contains("Fields[0].MinSelections\" value=\"2\"") || !html.Contains("Fields[0].MaxSelections\" value=\"3\""))
        throw new Exception("Question help or selection rules missing from the editor or preview.");

    var before = backend.Writes;
    form["command"] = "save";
    form["Fields[0].Type"] = "radio";
    using var invalid = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(form));
    Equal(HttpStatusCode.OK, invalid.StatusCode);
    if (!(await invalid.Content.ReadAsStringAsync()).Contains("role=\"alert\""))
        throw new Exception("Changing the field type silently discarded selection rules.");
    Equal(before, backend.Writes);
});
await Run("preview validates ordered steps and does not create a survey", async () =>
{
    var before = backend.Writes;
    var fields = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery, ["Title"] = "Safety check", ["command"] = "preview",
        ["Steps[0].Key"] = "basic", ["Steps[0].Title"] = "Step one", ["Steps[1].Key"] = "dates", ["Steps[1].Title"] = "Step two",
        ["Fields[0].Type"] = "number", ["Fields[0].Key"] = "amount", ["Fields[0].Min"] = "0.1",
        ["Fields[0].Label"] = "Amount", ["Fields[1].Key"] = "birth", ["Fields[1].Label"] = "Birthday",
        ["Fields[1].Type"] = "date", ["Fields[1].Step"] = "1"
    };
    var response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    response.EnsureSuccessStatusCode();
    var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    if (!html.Contains("1. Step one") || !html.Contains("2. Step two") || !html.Contains("type=\"date\""))
        throw new Exception("Named step preview missing.");
    fields["command"] = "up-step:1";
    response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("Steps[0].Title\" value=\"Step two") || !html.Contains("value=\"1\" selected=\"selected\">2. Step one"))
        throw new Exception("Reordered step lost its fields.");
    fields["command"] = "remove-step:1";
    response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("Birthday") || html.Contains("Step two")) throw new Exception("Removing a step lost or misordered fields.");
    Equal(before, backend.Writes);
});
await Run("imported editor text survives browser line endings and control character handling", async () =>
{
    const string title = "Ölçüm\r\n2026";
    const string stepTitle = "Başlık\tA\rB";
    const string question = "Talep\nBaşlığı\0!";
    const string option = "  first\r\nsecond|third\nlast\tline  ";
    const string literal = "json:\"literal\"";
    const string pattern = "^\\d+\r\n[A-Z]$";
    const string plainPattern = @"^\d+\\a\n$";
    var schema = JsonSerializer.SerializeToElement(new
    {
        display = "form", steps = new[] { new { key = "page", title = stepTitle, fields = new[] { "opt", "code", "plain" } } },
        components = new object[] {
            new { type = "radio", input = true, key = "opt", label = question, help = stepTitle,
                values = new[] { new { value = "a", label = option }, new { value = "b", label = literal }, new { value = "c", label = "  spaced  " } } },
            new { type = "textfield", input = true, key = "code", label = literal, validate = new { regex = pattern } },
            new { type = "textfield", input = true, key = "plain", label = "Code", validate = new { regex = plainPattern } }
        }
    });
    var survey = backend.ManagedSurvey;
    var draft = survey.Versions.Last() with { Title = title, Schema = schema };
    backend.ManagedSurvey = survey with { Versions = [draft] };
    try
    {
        var html = await http.GetStringAsync($"/survey-builder/edit/{survey.Id}");
        var form = new Dictionary<string, string> { ["__RequestVerificationToken"] = antiforgery, ["command"] = "save" };
        foreach (var name in new[] { "Id", "Revision", "VersionId", "Title", "Steps[0].Key", "Steps[0].Title",
            "Fields[0].Key", "Fields[0].Label", "Fields[0].Help", "Fields[1].Key", "Fields[1].Label", "Fields[1].Regex",
            "Fields[2].Key", "Fields[2].Label", "Fields[2].Regex" })
        {
            var match = Regex.Match(html, $"name=\"{Regex.Escape(name)}\" value=\"([^\"]*)\"");
            if (!match.Success) throw new Exception($"Missing {name}");
            form[name] = WebUtility.HtmlDecode(match.Groups[1].Value);
            if (form[name].Any(char.IsControl)) throw new Exception($"Unescaped control character in {name}");
        }
        Equal(plainPattern, form["Fields[2].Regex"]);
        form["Fields[0].Type"] = "radio";
        var choices = Regex.Match(html, @"name=""Fields\[0\]\.Choices""[^>]*>([^<]*)</textarea>");
        form["Fields[0].Choices"] = WebUtility.HtmlDecode(choices.Groups[1].Value).ReplaceLineEndings("\r\n");
        Equal(HttpStatusCode.Redirect, (await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(form))).StatusCode);
        var sent = backend.LastEdit;
        Equal(title, sent.GetProperty("title").GetString());
        var result = sent.GetProperty("schema");
        Equal(stepTitle, result.GetProperty("steps")[0].GetProperty("title").GetString());
        var fields = result.GetProperty("components");
        Equal(question, fields[0].GetProperty("label").GetString());
        Equal(stepTitle, fields[0].GetProperty("help").GetString());
        Equal(true, JsonElement.DeepEquals(schema.GetProperty("components")[0].GetProperty("values"), fields[0].GetProperty("values")));
        Equal(literal, fields[1].GetProperty("label").GetString());
        Equal(pattern, fields[1].GetProperty("validate").GetProperty("regex").GetString());
        Equal(plainPattern, fields[2].GetProperty("validate").GetProperty("regex").GetString());
        form["Fields[1].Regex"] = "json:\"broken";
        var invalid = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(form));
        Equal(HttpStatusCode.OK, invalid.StatusCode);
        if (!(await invalid.Content.ReadAsStringAsync()).Contains("role=\"alert\"")) throw new Exception("Malformed escape accepted.");
    }
    finally { backend.ManagedSurvey = survey; }
});
await Run("editor accepts a complete form with more than 1024 values", async () =>
{
    var form = new Dictionary<string, string> { ["__RequestVerificationToken"] = antiforgery, ["command"] = "preview", ["Title"] = "Medium" };
    for (var i = 0; i < 64; ++i)
    {
        var name = $"Fields[{i}].";
        form[name + "Key"] = $"question{i}";
        form[name + "Label"] = $"Question {i}";
        form[name + "Type"] = "textfield";
        form[name + "Required"] = form[name + "HideLabel"] = "false";
        form[name + "MinLength"] = "0";
        form[name + "MaxLength"] = "10000";
        form[name + "Rows"] = "3";
        form[name + "Choices"] = "yes|Evet\r\nno|Hayır";
        foreach (var key in new[] { "Parent", "When", "EqualsValue", "RequiredWhen", "RequiredValue", "Regex",
            "Min", "Max", "CompareOperator", "CompareField", "AllowedExtensions", "MaxSizeBytes",
            "Help", "MinSelections", "MaxSelections", "ExclusiveValue" })
            form[name + key] = "";
    }
    var response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(form));
    response.EnsureSuccessStatusCode();
    var html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("<legend>Question 63")) throw new Exception("Final field missing from preview.");
});
await Run("application managers cannot open platform console", async () =>
{
    Equal(HttpStatusCode.Redirect, (await http.GetAsync("/survey-platform")).StatusCode);
});
await Run("platform console renders application, survey, version and response selection", async () =>
{
    var platformLogin = await http.GetAsync("/test-platform-login");
    http.DefaultRequestHeaders.Remove("Cookie");
    http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", platformLogin.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0])));
    var route = "/survey-platform";
    for (var i = 0; i < 4; i++)
    {
        if (i != 2)
        {
            Equal(HttpStatusCode.BadRequest, (await http.GetAsync(route + "?skip=-1")).StatusCode);
            Equal(HttpStatusCode.BadRequest, (await http.GetAsync(route + "?skip=bad")).StatusCode);
        }
        var response = await http.GetAsync(route);
        Equal(HttpStatusCode.OK, response.StatusCode);
        if ((await response.Content.ReadAsStringAsync()).Contains(TestTokenProvider.Token)) throw new Exception("Token leaked.");
        route += "/" + Guid.NewGuid();
    }
});
await Run("C# developer tools are inaccessible until the host opts in", async () =>
{
    var developer = await http.GetAsync("/test-login?developer=1");
    http.DefaultRequestHeaders.Remove("Cookie");
    http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", developer.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])));
    Equal(HttpStatusCode.NotFound, (await http.GetAsync("/survey-builder/rules")).StatusCode);
    var html = await http.GetStringAsync($"/survey-builder/edit/{backend.ManagedSurvey.Id}");
    if (html.Contains("/rules\"") || !html.Contains("/assignments")) throw new Exception("Developer or assignment link visibility incorrect.");
});
app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SurveyUiOptions>>().Value.EnableDeveloperEditor = true;
await Run("opted-in developers use a separate route outside the survey designer", async () =>
{
    var html = await http.GetStringAsync($"/survey-builder/edit/{backend.ManagedSurvey.Id}");
    if (html.Contains("/rules\"")) throw new Exception("Developer tools linked from designer.");
});
await Run("developer form preserves source and sample when the central token expires", async () =>
{
    var expired = await http.GetAsync("/test-login?expired=1&developer=1");
    http.DefaultRequestHeaders.Remove("Cookie");
    var session = expired.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])
        .Concat(cookies.Where(c => c.Contains("Antiforgery")));
    http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", session));
    var route = $"/survey-builder/{Guid.NewGuid()}/versions/{Guid.NewGuid()}/rules";
    var fields = new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery, ["revision"] = Guid.NewGuid().ToString(), ["actionName"] = "save",
        ["source"] = "class RetainMe {} // </textarea><script>bad</script>", ["sample"] = "{\"value\":\"keep\"}"
    };
    var response = await http.PostAsync(route, new FormUrlEncodedContent(fields));
    Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    var html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("class RetainMe") || !html.Contains("keep") || html.Contains("<script>bad") || html.Contains(TestTokenProvider.Token))
        throw new Exception("Recovery page lost submitted text or allowed markup.");
});
await Run("configured ticket provider refuses expired access tokens", async () =>
{
    var expired = await http.GetAsync("/test-login?expired=1");
    http.DefaultRequestHeaders.Remove("Cookie");
    http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", expired.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0])));
    Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/test-token")).StatusCode);
    Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/survey-builder")).StatusCode);
    Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"/survey-response/{Guid.NewGuid()}")).StatusCode);
});
await Run("editor round-trips the supported nested contract and rejects invalid conditions", () =>
{
    using var fixture = JsonDocument.Parse(File.ReadAllText("contracts/choice-comment.schema.json"));
    var original = new SurveyDetails(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), [new SurveyVersion(Guid.NewGuid(), 1, "Uyum", fixture.RootElement, SurveyStatus.Draft, null)]);
    var editor = SurveyBuilder.Mvc.Models.SurveyEditor.From(original);
    var roundTrip = editor.Schema();
    SurveyContract.ValidateAnswers(roundTrip, JsonSerializer.SerializeToElement(new { service = new { selection = "yes", comment = "Good" }, features = new { selection = new { speed = true } } }));
    editor.Fields[1].When = "missing"; editor.Fields[1].EqualsValue = "yes";
    try { editor.Schema(); throw new Exception("Invalid condition accepted."); } catch (ArgumentException) { }
    return Task.CompletedTask;
});
Console.WriteLine($"Passed {count} native MVC/integration tests.");
await app.StopAsync();
async Task Run(string name, Func<Task> action) { await action(); count++; Console.WriteLine($"PASS {name}"); }
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
sealed class TestTokenProvider : ISurveyAccessTokenProvider
{
    public const string Token = "server-only-test-token";
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Token);
}
sealed class CentralStub : HttpMessageHandler
{
    public JsonElement LastEdit { get; private set; }
    private async Task<HttpResponseMessage> CaptureEditAsync(HttpRequestMessage request, CancellationToken token)
    {
        LastEdit = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(ManagedSurvey) };
    }
    public Guid InvalidSurveyId { get; } = Guid.NewGuid();
    public int Writes { get; private set; }
    public Guid ClosedVersion { get; private set; }
    public SurveyDetails ManagedSurvey { get; set; } = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        [new SurveyVersion(Guid.NewGuid(), 1, "Managed", JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() }), SurveyStatus.Published, DateTimeOffset.UtcNow)]);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization?.Parameter != TestTokenProvider.Token) throw new Exception("Missing server token.");
        if (request.Method == HttpMethod.Post) Writes++;
        var path = request.RequestUri!.AbsolutePath;
        if (path == $"/api/management/surveys/{InvalidSurveyId}")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create<SurveyDetails?>(null) });
        if (path == $"/api/management/surveys/{Guid.Empty}") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (path == "/api/management/surveys/" && request.Method == HttpMethod.Get)
        {
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri.Query);
            var surveys = Enumerable.Range(1, 26).Skip(int.Parse(query["skip"].ToString())).Take(int.Parse(query["take"].ToString()))
                .Select(i => new SurveyListItem(Guid.NewGuid(), $"Survey {i}")).ToArray();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(surveys) });
        }
        if (path.StartsWith($"/api/management/surveys/{ManagedSurvey.Id}"))
        {
            if (request.Method == HttpMethod.Put) return CaptureEditAsync(request, cancellationToken);
            if (path.EndsWith("/close"))
            {
                ClosedVersion = Guid.Parse(path.Split('/')[^2]);
                ManagedSurvey = ManagedSurvey with
                {
                    Revision = Guid.NewGuid(),
                    Versions = ManagedSurvey.Versions.Select(v => v.Id == ClosedVersion ? v with { Status = SurveyStatus.Closed } : v).ToArray()
                };
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(ManagedSurvey) });
        }
        if (path.StartsWith("/api/surveys/") && path.EndsWith("/progress"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = JsonContent.Create(new SurveyProgress(Guid.Parse(path.Split('/')[^2]),
                    request.Method == HttpMethod.Put ? Guid.NewGuid() : null, null, JsonSerializer.SerializeToElement(new { }), null)) });
        if (path.StartsWith("/api/surveys/"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = request.Method == HttpMethod.Get
                ? JsonContent.Create(new SurveyVersion(Guid.NewGuid(), 1, "Anket", JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() }), SurveyStatus.Published, DateTimeOffset.UtcNow))
                : JsonContent.Create(new SurveyReceipt(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow)) });
        if (request.RequestUri!.AbsolutePath == "/api/platform/applications/")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { new SurveyApplication(Guid.NewGuid(), "X", "X App", true) }) });
        if (request.RequestUri.AbsolutePath.StartsWith("/api/platform/") && request.RequestUri.AbsolutePath.EndsWith("/surveys"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { new SurveyListItem(Guid.NewGuid(), "Survey") }) });
        if (request.RequestUri!.AbsolutePath.EndsWith("statistics"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new SurveyStatistics(Guid.NewGuid(), 1, [])) });
        if (request.RequestUri.AbsolutePath.EndsWith("responses"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new ResponsePage(1, [new SurveyResponse(Guid.NewGuid(), "<script>attack</script>", DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(new { comment = "<script>attack</script>" }))])) });
        if (request.RequestUri.AbsolutePath.EndsWith("responses.csv"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Id,SubjectId,SubmittedAt,AnswersJson") });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new SurveyDetails(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                [new SurveyVersion(Guid.NewGuid(), 1, "Test", JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() }), SurveyStatus.Draft, null)]))
        });
    }
}
