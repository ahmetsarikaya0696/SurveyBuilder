using Survey.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration["Survey:RuleRunner"] = "Disabled";

// Yerel deneme için oturum açma sağlamayan geçici şema.
// Üretimde bu satırı kurumunuzun doğrulama kaydıyla değiştirin.
builder.Services.AddAuthentication("Local").AddCookie("Local", options =>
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
var app = builder.Build();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<SurveyHttpBoundary>();
app.MapSurveyApi();

if (app.Environment.IsDevelopment() && args.Contains("--migrate-survey"))
{
    await app.Services.MigrateSurveyAsync();
    return;
}

app.Run();
