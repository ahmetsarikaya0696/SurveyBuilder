using Microsoft.AspNetCore.Authentication.Cookies;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc;
using UiPackageConsumer.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
builder.Services.AddSurveyBuilderMvc();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddScoped<ISurveyAccessTokenProvider, HostTokenProvider>();
builder.Services.AddSurveyClient(new Uri(builder.Configuration["Survey:BaseAddress"] ?? "https://survey.example.com/"));
var app = builder.Build();
app.UseStaticFiles(); app.UseAuthentication(); app.UseAuthorization(); app.UseAntiforgery();
app.MapControllers(); app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

sealed class HostTokenProvider : ISurveyAccessTokenProvider
{
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("Integrate the host identity provider before making central API requests.");
}
