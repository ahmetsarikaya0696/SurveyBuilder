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
app.MapSurveyApi();
app.Run();
