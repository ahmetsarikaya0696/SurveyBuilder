using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Survey.Api;
using Survey.Persistence;
using SurveyBuilder.Client;

var path = Path.Combine(Path.GetTempPath(), $"survey-http-{Guid.NewGuid():N}.db");
var builder = WebApplication.CreateBuilder();
builder.WebHost.UseTestServer();
builder.Logging.ClearProviders();
var sql = Environment.GetEnvironmentVariable("SURVEY_TEST_SQLSERVER");
var sqlConnection = string.IsNullOrWhiteSpace(sql) ? null : new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(sql)
    { InitialCatalog = $"SurveyHttpTest_{Guid.NewGuid():N}", Pooling = false }.ToString();
builder.Services.AddDbContextFactory<SurveyDbContext>(o =>
{
    if (sqlConnection is null) o.UseSqlite($"Data Source={path};Pooling=False"); else o.UseSqlServer(sqlConnection);
});
// Test-only scheme: production host exclusively uses JWT bearer validation.
builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("Test", _ => { });
var fixture = Environment.GetEnvironmentVariable("SURVEY_TEST_RULE_CONTAINER") == "1" ? null : new FixtureRuleRunner();
if (fixture is not null) builder.Services.AddSingleton<Survey.Core.IRuleRunner>(fixture);
builder.Services.AddSurveyApi();
await using var app = builder.Build();
app.UseAuthentication(); app.UseAuthorization(); app.UseMiddleware<SurveyHttpBoundary>(); app.MapSurveyApi();
var factory = app.Services.GetRequiredService<IDbContextFactory<SurveyDbContext>>();
await using (var db = await factory.CreateDbContextAsync())
{
    if (sqlConnection is null) await db.Database.EnsureCreatedAsync(); else await db.Database.MigrateAsync();
}
var registry = new ApplicationRegistry(factory);
var x = await registry.RegisterAsync("X", "X App");
var y = await registry.RegisterAsync("Y", "Y App");
TestAuthentication.Applications = new() { ["X"] = x.Id, ["Y"] = y.Id };
await app.StartAsync();
using var http = app.GetTestClient();
var token = new TestToken();
var client = new SurveyClient(http, token);
var count = 0;
try
{
    await Run("anonymous and invalid identity are rejected", async () =>
    {
        Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/management/surveys/")).StatusCode);
        using var bad = Request(HttpMethod.Get, "/api/management/surveys/", "invalid");
        Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(bad)).StatusCode);
        using var missing = Request(HttpMethod.Get, "/api/management/surveys/", "missing");
        Equal(HttpStatusCode.Forbidden, (await http.SendAsync(missing)).StatusCode);
    });
    await Run("host credentials work without a Bearer token", async () =>
    {
        var custom = SurveyClient.WithAuthentication(http, new HostAuthentication());
        var items = await custom.ListAsync();
        Equal(0, items.Count);
    });
    SurveyDetails survey = null!;
    await Run("typed client creates and lists only its application's surveys", async () =>
    {
        token.Value = "X.manage";
        survey = await client.CreateAsync("HTTP Survey", Schema());
        Equal(x.Id, survey.ApplicationId);
        Equal(1, (await client.ListAsync()).Count);
        token.Value = "Y.manage";
        Equal(0, (await client.ListAsync()).Count);
        await Failure(HttpStatusCode.NotFound, () => client.GetAsync(survey.Id));
        await Failure(HttpStatusCode.NotFound, () => client.PublishAsync(survey.Id, survey.Versions[0].Id, survey.Revision));
    });
    await Run("respondent cannot see drafts or management history", async () =>
    {
        token.Value = "X.respond";
        await Failure(HttpStatusCode.Forbidden, () => client.GetAsync(survey.Id));
        await Failure(HttpStatusCode.NotFound, () => client.GetPublishedAsync(survey.Id));
    });
    await Run("publication and stale revision conflicts use HTTP contract", async () =>
    {
        token.Value = "X.manage";
        var stale = survey.Revision;
        survey = await client.PublishAsync(survey.Id, survey.Versions[0].Id, survey.Revision);
        await Failure(HttpStatusCode.Conflict, () => client.CloseAsync(survey.Id, survey.Versions[0].Id, stale));
    });
    await Run("token subject owns response and identical retry returns the same receipt", async () =>
    {
        token.Value = "X.respond";
        var version = await client.GetPublishedAsync(survey.Id);
        Equal(SurveyStatus.Published, version.Status);
        var input = new SaveSurveyStep(null, 0, 1, Answers());
        var progress = await client.SaveStepAsync(survey.Id, version.Id, input);
        Equal(progress.Revision, (await client.GetProgressAsync(survey.Id, version.Id)).Revision);
        await Failure(HttpStatusCode.Conflict, () => client.SaveStepAsync(survey.Id, version.Id, input));
        var first = await client.SubmitDraftAsync(survey.Id, version.Id, Answers(), progress.Revision);
        Equal(first.Id, (await client.GetProgressAsync(survey.Id, version.Id)).ReceiptId!.Value);
        var second = await client.SubmitAsync(survey.Id, version.Id, Answers());
        Equal(first.Id, second.Id);
        await Failure(HttpStatusCode.BadRequest, () => client.SubmitAsync(survey.Id, version.Id, JsonSerializer.SerializeToElement(new { })));
        await Failure(HttpStatusCode.Conflict, () => client.SubmitAsync(survey.Id, version.Id, Answers("Different")));
        token.Value = "Y.respond";
        await Failure(HttpStatusCode.NotFound, () => client.SubmitAsync(survey.Id, version.Id, Answers()));
    });
    await Run("unknown body identity cannot bypass application scope", async () =>
    {
        using var request = Request(HttpMethod.Post, $"/api/surveys/{survey.Id}/versions/{survey.Versions[0].Id}/responses", "Y.respond");
        request.Content = JsonContent.Create(new { applicationId = x.Id, subjectId = "victim", answers = Answers() });
        Equal(HttpStatusCode.NotFound, (await http.SendAsync(request)).StatusCode);
    });
    await Run("oversized and malformed bodies are rejected", async () =>
    {
        using var large = Request(HttpMethod.Post, "/api/management/surveys/", "X.manage");
        large.Content = new StringContent(new string('x', 310 * 1024));
        Equal(HttpStatusCode.RequestEntityTooLarge, (await http.SendAsync(large)).StatusCode);
        using var invalid = Request(HttpMethod.Post, "/api/management/surveys/", "X.manage");
        invalid.Content = new StringContent("{broken", System.Text.Encoding.UTF8, "application/json");
        Equal(HttpStatusCode.BadRequest, (await http.SendAsync(invalid)).StatusCode);
    });
    await Run("registration requires central administrator permission", async () =>
    {
        using var denied = Request(HttpMethod.Post, "/api/applications", "X.manage");
        denied.Content = JsonContent.Create(new { code = "Z", name = "Z App" });
        Equal(HttpStatusCode.Forbidden, (await http.SendAsync(denied)).StatusCode);
        using var allowed = Request(HttpMethod.Post, "/api/applications", "platform");
        allowed.Content = JsonContent.Create(new { code = "Z", name = "Z App" });
        Equal(HttpStatusCode.OK, (await http.SendAsync(allowed)).StatusCode);
    });
    await Run("client revision editing and closure round-trip", async () =>
    {
        token.Value = "X.manage";
        survey = await client.GetAsync(survey.Id);
        survey = await client.StartRevisionAsync(survey.Id, survey.Revision);
        var draft = survey.Versions[^1];
        survey = await client.EditAsync(survey.Id, draft.Id, survey.Revision, "Updated", Schema());
        survey = await client.PublishAsync(survey.Id, draft.Id, survey.Revision);
        Equal("Updated", survey.Versions[^1].Title);
        await client.CloseAsync(survey.Id, draft.Id, survey.Revision);
        token.Value = "X.respond";
        await Failure(HttpStatusCode.NotFound, () => client.GetPublishedAsync(survey.Id));
    });
    await Run("reporting client enforces management scope and bounded paging", async () =>
    {
        token.Value = "X.manage";
        var versionId = survey.Versions[0].Id;
        Equal(1L, (await client.GetStatisticsAsync(survey.Id, versionId)).Responses);
        Equal(1L, (await client.GetResponsesAsync(survey.Id, versionId)).Total);
        Equal(0, (await client.GetResponsesAsync(survey.Id, versionId, 10)).Items.Count);
        if (!System.Text.Encoding.UTF8.GetString(await client.GetResponsesCsvAsync(survey.Id, versionId)).StartsWith("Id,SubjectId")) throw new Exception("Missing CSV header.");
        await Failure(HttpStatusCode.BadRequest, () => client.GetResponsesAsync(survey.Id, versionId, -1));
        token.Value = "Y.manage";
        await Failure(HttpStatusCode.NotFound, () => client.GetStatisticsAsync(survey.Id, versionId));
        await Failure(HttpStatusCode.NotFound, () => client.GetResponsesCsvAsync(survey.Id, versionId));
        token.Value = "X.respond";
        await Failure(HttpStatusCode.Forbidden, () => client.GetResponsesAsync(survey.Id, versionId));
    });
    await Run("only platform administrators can select another application for reporting", async () =>
    {
        var url = $"/api/platform/applications/{x.Id}/surveys/{survey.Id}/versions/{survey.Versions[0].Id}/statistics";
        using var denied = Request(HttpMethod.Get, url, "Y.manage");
        Equal(HttpStatusCode.Forbidden, (await http.SendAsync(denied)).StatusCode);
        using var allowed = Request(HttpMethod.Get, url, "platform");
        Equal(HttpStatusCode.OK, (await http.SendAsync(allowed)).StatusCode);
        using var wrong = Request(HttpMethod.Get, url.Replace(x.Id.ToString(), y.Id.ToString()), "platform");
        Equal(HttpStatusCode.NotFound, (await http.SendAsync(wrong)).StatusCode);
        using var list = Request(HttpMethod.Get, "/api/platform/applications/", "platform");
        Equal(HttpStatusCode.OK, (await http.SendAsync(list)).StatusCode);
    });
    await Run("C# rule authoring, Roslyn positions, tenant isolation, preview, publication and enforced submissions",
        () => RuleWorkflowChecks.VerifyAsync(client, token, http, Schema(), fixture));
    await Run("developer metadata preserves the full visibility condition for a nested field", async () =>
    {
        token.Value = "X.manage";
        var schema = JsonSerializer.SerializeToElement(new
        {
            display = "form", components = new object[] {
                new { type = "radio", key = "choice", label = "Seçim", input = true,
                    values = new[] { new { label = "Evet", value = "yes" }, new { label = "Hayır", value = "no" } } },
                new { type = "container", key = "group", label = "Grup", input = true, tree = true, components = new[] {
                    new { type = "textfield", key = "comment", label = "Açıklama", input = true,
                        conditional = new { show = true, when = "choice", eq = "no" } }
                } }
            }
        });
        var stored = await client.CreateAsync("Koşul", schema);
        token.Value = "X.rules";
        var document = await client.GetRulesAsync(stored.Id, stored.Versions.Single().Id);
        Equal(new RuleCondition("choice", "no"), document.Fields.Single(f => f.Path == "group.comment").Condition);
    });
    await Run("health distinguishes migrated SQL readiness from missing schema without leaking details", async () =>
    {
        var live = await http.GetAsync("/health/live");
        Equal(HttpStatusCode.OK, live.StatusCode);
        if (!live.Headers.Contains("X-Correlation-ID")) throw new Exception("Missing correlation identity.");
        Equal(sqlConnection is null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, (await http.GetAsync("/health/ready")).StatusCode);
        await using (var db = await factory.CreateDbContextAsync()) await db.Database.EnsureDeletedAsync();
        var notReady = await http.GetAsync("/health/ready");
        Equal(HttpStatusCode.ServiceUnavailable, notReady.StatusCode);
        Equal("", await notReady.Content.ReadAsStringAsync());
        Equal(HttpStatusCode.OK, (await http.GetAsync("/health/live")).StatusCode);
    });
    Console.WriteLine($"Passed {count} HTTP/client integration tests.");
}
finally
{
    await app.StopAsync();
    await using var db = await factory.CreateDbContextAsync();
    await db.Database.EnsureDeletedAsync();
}

async Task Run(string name, Func<Task> action) { await action(); count++; Console.WriteLine($"PASS {name}"); }
static HttpRequestMessage Request(HttpMethod method, string url, string token) => new(method, url) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } };
static JsonElement Schema() { using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-comment.schema.json"))); return doc.RootElement.Clone(); }
static JsonElement Answers(string comment = "Good") => JsonSerializer.SerializeToElement(new { service = new { selection = "yes", comment }, features = new { selection = new { speed = true }, comment = "" } });
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
static async Task Failure(HttpStatusCode expected, Func<Task> action)
{
    try { await action(); } catch (SurveyApiException error) { Equal(expected, error.StatusCode!.Value); return; }
    throw new Exception($"Expected HTTP {expected}.");
}
sealed class HostAuthentication : ISurveyAuthenticationProvider
{
    public Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Headers.Authorization = new AuthenticationHeaderValue("TestHost", "X.manage");
        return Task.CompletedTask;
    }
}

sealed class TestToken : ISurveyAccessTokenProvider
{
    public string Value { get; set; } = "X.manage";
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Value);
}
sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public static Dictionary<string, Guid> Applications { get; set; } = [];
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = Request.Headers.Authorization.ToString().Replace("Bearer ", "", StringComparison.Ordinal);
        if (token == "TestHost X.manage") token = "X.manage";
        List<Claim> claims = [];
        if (token == "platform") claims.Add(new("permission", "survey.platform"));
        else if (token == "missing") claims.Add(new("permission", "survey.manage"));
        else
        {
            var parts = token.Split('.');
            if (parts.Length != 2 || !Applications.TryGetValue(parts[0], out var app) || parts[1] is not ("manage" or "respond" or "rules"))
                return Task.FromResult(AuthenticateResult.NoResult());
            claims.AddRange([new("application_id", app.ToString()), new("permission", "survey." + parts[1]), new("sub", "123")]);
        }
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
    }
}
