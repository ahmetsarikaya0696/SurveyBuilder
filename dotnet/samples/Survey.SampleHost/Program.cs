using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Survey.Api;
using Survey.Persistence;
using Survey.SampleHost.Components;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc;
using SurveyBuilder.Excel;

// Development-only fixture: one local API and two independent consuming applications.
// No production secrets, login shortcut or SQLite configuration is included in the UI packages.
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "Development")
    throw new InvalidOperationException("Sample host requires ASPNETCORE_ENVIRONMENT=Development and must not be deployed.");
var signingKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
var database = Path.Combine(Path.GetTempPath(), $"survey-sample-{Guid.NewGuid():N}.db");
var centralBuilder = WebApplication.CreateBuilder(args);
centralBuilder.WebHost.UseUrls("http://127.0.0.1:5090");
centralBuilder.Services.AddDbContextFactory<SurveyDbContext>(o => o.UseSqlite($"Data Source={database};Pooling=False"));
centralBuilder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new() { ValidateIssuer = true, ValidIssuer = "survey-sample", ValidateAudience = true, ValidAudience = "survey-api", ValidateIssuerSigningKey = true, IssuerSigningKey = signingKey, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(5) };
});
centralBuilder.Configuration["Survey:AllowUnassigned"] = "true";
centralBuilder.Services.AddSurveyApi();
await using var central = centralBuilder.Build();
central.UseAuthentication(); central.UseAuthorization(); central.UseMiddleware<SurveyHttpBoundary>(); central.MapSurveyApi();
var factory = central.Services.GetRequiredService<IDbContextFactory<SurveyDbContext>>();
await using (var db = await factory.CreateDbContextAsync()) await db.Database.EnsureCreatedAsync();
var registry = new ApplicationRegistry(factory);
var applicationX = await registry.RegisterAsync("X", "X Sample");
var applicationY = await registry.RegisterAsync("Y", "Y Sample");
using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-comment.schema.json")));
var surveyX = await new SurveyService(factory, new(applicationX.Id)).CreateAsync("X örnek anketi", document.RootElement);
var surveyY = await new SurveyService(factory, new(applicationY.Id)).CreateAsync("Y örnek anketi", document.RootElement);
await central.StartAsync();
await using var hostX = BuildConsumer("X", applicationX.Id, surveyX.Id, 5091);
await using var hostY = BuildConsumer("Y", applicationY.Id, surveyY.Id, 5092);
try
{
    await hostX.StartAsync(); await hostY.StartAsync();
    Console.WriteLine($"Sample X: http://127.0.0.1:5091/sample/sign-in ; survey {surveyX.Id}");
    Console.WriteLine($"Sample Y: http://127.0.0.1:5092/sample/sign-in ; survey {surveyY.Id}");
    await Task.WhenAll(central.WaitForShutdownAsync(), hostX.WaitForShutdownAsync(), hostY.WaitForShutdownAsync());
}
finally { await using var db = await factory.CreateDbContextAsync(); await db.Database.EnsureDeletedAsync(); }

WebApplication BuildConsumer(string code, Guid applicationId, Guid surveyId, int port)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.WebHost.UseUrls($"http://127.0.0.1:{port}").UseStaticWebAssets();
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => { o.Cookie.Name = "SurveySample" + code; o.LoginPath = "/sample/sign-in"; });
    builder.Services.AddAuthorization();
    builder.Services.AddCascadingAuthenticationState();
    builder.Services.AddRazorComponents().AddInteractiveServerComponents();
    builder.Services.AddSingleton<ISurveyAccessTokenProvider>(new SampleTokenProvider(applicationId, signingKey));
    builder.Configuration["Survey:BaseAddress"] = "http://127.0.0.1:5090/";
    builder.Configuration["Survey:Ui:EnableDeveloperEditor"] = "true";
    builder.Services.AddSurveyIntegration(builder.Configuration);
    builder.Services.AddSurveyBuilderExcel();
    var app = builder.Build();
    var wasmRoot = Environment.GetEnvironmentVariable("WASM_SAMPLE_ROOT");
    if (!string.IsNullOrWhiteSpace(wasmRoot))
    {
        var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.GetFullPath(wasmRoot));
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files, RequestPath = "/wasm" });
        var contentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
        contentTypes.Mappings[".dat"] = "application/octet-stream";
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files, RequestPath = "/wasm", ContentTypeProvider = contentTypes });
    }
    app.UseStaticFiles(); app.UseAuthentication(); app.UseAuthorization(); app.UseAntiforgery();
    app.MapControllers();
    app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    app.MapGet("/sample/sign-in", async (HttpContext context) =>
    {
        await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "sample-user"), new Claim(ClaimTypes.Name, code + " sample user"), new Claim(ClaimTypes.Role, "SurveyAdministrator"), new Claim(ClaimTypes.Role, "SurveyDeveloper")], CookieAuthenticationDefaults.AuthenticationScheme)));
        return Results.Redirect("/");
    });
    app.MapGet("/sample/info", () => new { application = code, surveyId }).RequireAuthorization();
    app.MapGet("/sample/api/surveys/{id:guid}", async (Guid id, SurveyClient client) =>
    {
        try { return Results.Ok(await client.GetPublishedAsync(id)); }
        catch (SurveyApiException error) { return Results.StatusCode((int)error.StatusCode!.Value); }
    }).RequireAuthorization();
    app.MapPost("/sample/api/surveys/{id:guid}/versions/{versionId:guid}/responses", async (Guid id, Guid versionId, JsonElement answers, HttpContext context, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, SurveyClient client) =>
    {
        try { await antiforgery.ValidateRequestAsync(context); }
        catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException) { return Results.BadRequest(); }
        try { return Results.Ok(await client.SubmitAsync(id, versionId, answers)); }
        catch (SurveyApiException error) { return Results.StatusCode((int)error.StatusCode!.Value); }
    }).RequireAuthorization();
    return app;
}

sealed class SampleTokenProvider(Guid applicationId, SecurityKey key) : ISurveyAccessTokenProvider
{
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var token = new JwtSecurityToken("survey-sample", "survey-api",
            [new("application_id", applicationId.ToString()), new("sub", "sample-user"), new("permission", "survey.manage"), new("permission", "survey.rules"), new("permission", "survey.respond")],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return ValueTask.FromResult(new JwtSecurityTokenHandler().WriteToken(token));
    }
}
