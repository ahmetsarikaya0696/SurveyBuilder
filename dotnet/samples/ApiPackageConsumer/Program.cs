using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Survey.Api;
using Survey.Persistence;
using System.Net;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Configuration["ConnectionStrings:Survey"] = "Server=localhost;Database=SurveyOffline;Integrated Security=True;Connect Timeout=1;ConnectRetryCount=0";
builder.Configuration["Survey:RuleRunner"] = "Disabled";
builder.Services.AddAuthentication("Test").AddCookie("Test", options =>
{
    options.Events.OnRedirectToLogin = ctx =>
    {
        ctx.Response.StatusCode = 401;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        ctx.Response.StatusCode = 403;
        return Task.CompletedTask;
    };
});
builder.Services.AddSurveyApi(builder.Configuration);
await using var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<SurveyHttpBoundary>();
app.MapSurveyApi();
await using var db = await app.Services.GetRequiredService<IDbContextFactory<SurveyDbContext>>().CreateDbContextAsync();
var migrations = db.Database.GetMigrations().ToArray();
if (migrations.Length < 3 || !db.GetService<IMigrator>().GenerateScript().Contains("CREATE TABLE"))
    throw new Exception("Migration SQL generation failed");
Console.WriteLine(string.Join(", ", migrations));
await app.StartAsync();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
foreach (var (path, status) in new[]{("/health/live",200),("/api/management/surveys/",401),("/api/surveys/"+Guid.NewGuid(),401)})
{
    using var result = await http.GetAsync(path);
    if ((int)result.StatusCode != status) throw new Exception($"{path}: {result.StatusCode}");
    Console.WriteLine($"PASS {path} {status}");
}
await app.StopAsync();
