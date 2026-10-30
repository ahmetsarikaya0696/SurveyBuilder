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
await Run("native editor has no script dependency and accepts HTML form posts", async () =>
{
    var response = await http.GetAsync("/survey-builder/edit");
    var html = await response.Content.ReadAsStringAsync();
    if (html.Contains("<script") || html.Contains("formio")) throw new Exception("Editor still depends on JavaScript.");
    var fields = new Dictionary<string,string> { ["__RequestVerificationToken"] = antiforgery, ["Title"] = "Native", ["command"] = "template" };
    response = await http.PostAsync("/survey-builder/editor", new FormUrlEncodedContent(fields));
    Equal(HttpStatusCode.OK, response.StatusCode);
    html = await response.Content.ReadAsStringAsync();
    if (!html.Contains("Fields[1].When") || !html.Contains("service")) throw new Exception("C# template missing.");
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
    var receipt = await bff.SubmitAsync(id, version, JsonSerializer.SerializeToElement(new { }));
    if (receipt.Id == Guid.Empty) throw new Exception("Missing receipt.");
    var csrf = await http.GetStringAsync("/survey-response/csrf");
    if (csrf.Contains(TestTokenProvider.Token)) throw new Exception("Bearer token leaked through BFF.");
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
        var response = await http.GetAsync(route);
        Equal(HttpStatusCode.OK, response.StatusCode);
        if ((await response.Content.ReadAsStringAsync()).Contains(TestTokenProvider.Token)) throw new Exception("Token leaked.");
        route += "/" + Guid.NewGuid();
    }
});
await Run("configured ticket provider refuses expired access tokens", async () =>
{
    var expired = await http.GetAsync("/test-login?expired=1");
    http.DefaultRequestHeaders.Remove("Cookie");
    http.DefaultRequestHeaders.Add("Cookie", string.Join("; ", expired.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0])));
    Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/test-token")).StatusCode);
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
    public int Writes { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization?.Parameter != TestTokenProvider.Token) throw new Exception("Missing server token.");
        if (request.Method == HttpMethod.Post) Writes++;
        if (request.RequestUri!.AbsolutePath.StartsWith("/api/surveys/"))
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
