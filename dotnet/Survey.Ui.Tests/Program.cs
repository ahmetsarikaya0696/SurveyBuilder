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
builder.Services.AddSurveyBuilderMvc();
builder.Services.AddSingleton<ISurveyAccessTokenProvider, TestTokenProvider>();
var backend = new CentralStub();
builder.Services.AddSurveyClient(new Uri("https://central.invalid/")).ConfigurePrimaryHttpMessageHandler(() => backend);
await using var app = builder.Build();
app.UseStaticFiles(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
// Only the test host exposes a test login. Production identity stays with the consuming application.
app.MapGet("/test-login", async (HttpContext context) =>
{
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "manager"), new Claim(ClaimTypes.Role, "SurveyAdministrator")], CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignInAsync(new ClaimsPrincipal(identity));
    return Results.Ok();
});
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
    antiforgery = WebUtility.HtmlDecode(Regex.Match(html, "id=\"csrf\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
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
await Run("both UI modules serve packaged static assets", async () =>
{
    foreach (var path in new[] { "SurveyBuilder.Mvc/editor.js", "SurveyBuilder.Mvc/formio.full.min.js", "SurveyBuilder.Mvc/contract.js", "SurveyBuilder.Blazor/loader.js", "SurveyBuilder.Blazor/formio.full.min.css" })
        Equal(HttpStatusCode.OK, (await http.GetAsync("/_content/" + path)).StatusCode);
});
Console.WriteLine($"Passed {count} MVC/static-asset tests.");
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
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new SurveyDetails(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                [new SurveyVersion(Guid.NewGuid(), 1, "Test", JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() }), SurveyStatus.Draft, null)]))
        });
    }
}
