using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Survey.Api;
using Survey.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContextFactory<SurveyDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString("Survey") ?? throw new InvalidOperationException("ConnectionStrings:Survey is required.")));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Authority = builder.Configuration["Authentication:Authority"]
        ?? throw new InvalidOperationException("Authentication:Authority is required.");
    options.Audience = builder.Configuration["Authentication:Audience"]
        ?? throw new InvalidOperationException("Authentication:Audience is required.");
    options.MapInboundClaims = false;
    options.RequireHttpsMetadata = true;
});
builder.Services.AddSurveyApi();
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<SurveyHttpBoundary>();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapGet("/health/ready", async (IDbContextFactory<SurveyDbContext> factory, CancellationToken ct) =>
{
    try
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Database.CanConnectAsync(ct) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any()
            ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503);
    }
    catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(503); }
}).AllowAnonymous();
app.MapSurveyApi();
app.Run();
