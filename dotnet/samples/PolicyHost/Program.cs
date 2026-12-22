using SurveyIntegration;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Antiforgery;

foreach (var scenario in new[] { "Omitted", "Partial", "Invalid", "Full" })
{
Console.WriteLine(scenario);
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Configuration["ConnectionStrings:Survey"]="Server=localhost;Database=Demo;Integrated Security=True";
builder.Configuration["Survey:RuleRunner"]="Disabled";
builder.Configuration["Survey:Hosting:Mode"]="InProcess";
if (scenario == "Full")
    foreach (var key in new[]{"Management","Respondent","Platform","Rules","Health"})
        builder.Configuration["Survey:Hosting:"+key]="Host."+key;
if (scenario == "Partial") builder.Configuration["Survey:Hosting:Management"]="Host.Management";
if (scenario == "Invalid") builder.Configuration["Survey:Hosting:Management"]="Missing";

builder.Services.AddAuthorization(options =>
{
    options.DefaultPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("host","Health").Build();
    foreach(var key in new[]{"Management","Respondent","Platform","Rules","Health"})
    {
        options.AddPolicy("Host."+key,p=>p.RequireClaim("host",key));
    }
});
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
if (scenario == "Partial") builder.Configuration["Survey:Hosting:PathPrefix"] = "kurum/anket";
builder.Services.AddHostedSurveys(builder.Configuration);
await using var app = builder.Build();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
if (scenario == "Invalid")
{
    try { await app.MapHostedSurveysAsync(); }
    catch (InvalidOperationException ex) when (ex.Message.Contains("Missing"))
    {
        Console.WriteLine("PASS invalid policy rejected");
        continue;
    }
    throw new Exception("Unknown policy accepted");
}
await app.MapHostedSurveysAsync();
await app.StartAsync();
using var http = new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(app.Urls.Single())};
async Task Check(string path, int code,bool post=false)
{
    using var result=post ? await http.PostAsJsonAsync(path,new {}) : await http.GetAsync(path);
    if ((int)result.StatusCode!=code) throw new Exception($"{path} got {result.StatusCode}, expected {code}");
    Console.WriteLine($"PASS {path} {code}");
}
var root = scenario == "Partial" ? "/kurum/anket" : "/survey-service";
if (scenario == "Partial") await Check("/survey-service/health/live",404);
await Check(root+"/health/live",401);
await Check(root+"/api/management/surveys/",401);
await Check(root+"/api/surveys/"+Guid.NewGuid(),401);
void Sign(string permission,string host)
{
    var options=app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>().Get("Test");
    var id=new ClaimsIdentity("Test");
    id.AddClaim(new("application_id", Guid.NewGuid().ToString()));
    id.AddClaim(new("permission",permission));
    id.AddClaim(new("host",host));
    var cookie=options.TicketDataFormat.Protect(new AuthenticationTicket(new ClaimsPrincipal(id),"Test"));
    http.DefaultRequestHeaders.Remove("Cookie");
    http.DefaultRequestHeaders.Add("Cookie",options.Cookie.Name+"="+cookie);
}
Sign("survey.manage","Health");
await Check(root+"/health/live",200);
if (scenario != "Full")
{
    await Check(root+"/api/management/surveys/",scenario == "Partial" ? 403 : 400,true);
    Sign("survey.manage","Management");
    await Check(root+"/health/live",403);
    await Check(root+"/api/management/surveys/",scenario == "Partial" ? 400 : 403,true);
    Sign("survey.respond","Health");
    await Check(root+"/api/management/surveys/",403);
    await app.StopAsync();
    continue;
}
await Check(root+"/api/management/surveys/",403);
Sign("survey.respond","Management");
await Check(root+"/api/management/surveys/",403);
Sign("survey.manage","Management");
await Check(root+"/api/management/surveys/",400,true);
Sign("survey.respond","Respondent");
await Check(root+"/api/surveys/"+Guid.NewGuid(),403);
Sign("survey.platform","Management");
await Check(root+"/api/applications",403,true);
Sign("survey.rules","Management");
await Check(root+"/api/developer/surveys/",403);
await app.StopAsync();
}
