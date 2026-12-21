using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Survey.Api;
using Survey.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContextFactory<SurveyDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString("Survey") ?? throw new InvalidOperationException("ConnectionStrings:Survey is required.")));
var mode = builder.Configuration["Authentication:Mode"] ?? "Bearer";
if (mode is not ("Bearer" or "Basic" or "Mixed"))
    throw new InvalidOperationException("Authentication:Mode must be Bearer, Basic or Mixed.");
var auth = builder.Services.AddAuthentication(mode);
if (mode is "Basic" or "Mixed")
{
    builder.Services.AddSingleton(BasicAccount.Load(builder.Configuration));
    auth.AddScheme<AuthenticationSchemeOptions, BasicHandler>("Basic", _ => { });
}
if (mode == "Mixed")
    auth.AddPolicyScheme("Mixed", null, options => options.ForwardDefaultSelector = context =>
        context.Request.Headers.Authorization.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)
            ? "Basic" : JwtBearerDefaults.AuthenticationScheme);
if (mode is "Bearer" or "Mixed")
    auth.AddJwtBearer(options =>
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
app.MapSurveyApi();
app.Run();
