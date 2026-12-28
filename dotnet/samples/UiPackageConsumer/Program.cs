using Microsoft.AspNetCore.Authentication.Cookies;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc;
using SurveyBuilder.Excel;
using UiPackageConsumer.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
builder.Services.AddSurveyIntegration(builder.Configuration);
builder.Services.AddSurveyBuilderExcel();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();
app.UseStaticFiles(); app.UseAuthentication(); app.UseAuthorization(); app.UseAntiforgery();
app.MapControllers(); app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
