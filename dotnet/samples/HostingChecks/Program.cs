using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Survey.Persistence;
using SurveyBuilder.Client;
using SurveyBuilder.Hosting;

static void Expect(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

using var attachments = new AttachmentFixture();
await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
Guid application;
{
    var init = WebApplication.CreateBuilder();
    init.Logging.ClearProviders();
    init.Services.AddDbContextFactory<SurveyDbContext>(o => o.UseSqlite(connection));
    await using var setup = init.Build();
    await using var db = await setup.Services.GetRequiredService<IDbContextFactory<SurveyDbContext>>().CreateDbContextAsync();
    await db.Database.EnsureCreatedAsync();
    application = await setup.Services.RegisterSurveyApplicationAsync("PORTAL","Portal");
    Expect(application != Guid.Empty && await setup.Services.RegisterSurveyApplicationAsync("portal","Portal")==application,"idempotent registration");
}

// TestServer only. No real users, external network or production authentication.
async Task<WebApplication> Host(TestServer? api = null)
{
    var b = WebApplication.CreateBuilder();
    b.WebHost.UseTestServer();
    b.Logging.ClearProviders();
    b.Configuration["Survey:Hosting:Mode"]=api==null ? "InProcess" : "Remote";
    b.Configuration["Survey:Hosting:PermissionRoles:survey.respond"]="Participant";
    b.Configuration["Survey:Hosting:ApplicationId"]=application.ToString();
    b.Configuration["Survey:Hosting:ExposeApi"]=(api==null).ToString();
    b.Configuration["Survey:Hosting:RemoteAntiforgery"]=(api!=null).ToString();
    b.Configuration["Survey:BaseAddress"]="https://localhost/survey-service/";
    b.Configuration["Survey:RuleRunner"]="Disabled";
    b.Configuration["Survey:Files:Directory"] = attachments.DirectoryPath;
    b.Services.AddSingleton<ISurveyFileScanner>(attachments);
    b.Services.AddAuthentication("test").AddCookie("test", o => {
        o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode=403; return Task.CompletedTask; };
        o.Events.OnRedirectToLogin = c => { c.Response.StatusCode=401; return Task.CompletedTask; };
    });
    b.Services.AddSurveyModule(b.Configuration, o=>o.UseSqlite(connection));
    if (api!=null)
        b.Services.AddHttpClient(nameof(SurveyClient)).ConfigurePrimaryHttpMessageHandler(()=>api.CreateHandler());
    var app=b.Build();
    app.UseRouting();
    app.UseAuthentication();
    app.Use(async (ctx,next)=>{
        var token=ctx.Request.Headers.Authorization.ToString();
        if (token.StartsWith("Bearer "))
        {
            if (ctx.Request.Cookies.ContainsKey(".AspNetCore.test")) throw new Exception("Leaked browser cookie");
            ctx.User=Principal(token[7..]);
        }
        await next();
    });
    app.UseAuthorization();
    await app.MapHostedSurveysAsync();
    app.MapControllers();
    app.MapGet("/test-login/{id}", async (string id,HttpContext ctx)=>{
        var props=new AuthenticationProperties();
        props.StoreTokens(new AuthenticationToken[] {
            new(){Name="access_token",Value=id},
            new(){Name="expires_at",Value=DateTimeOffset.UtcNow.AddMinutes(15).ToString("O")}
        });
        await ctx.SignInAsync("test",Principal(id),props);
    });
    app.MapPost("/test-create",async (ISurveyOperations operations)=>{
        var schema=JsonSerializer.SerializeToElement(new {display="form",components=new[]{
            new {type="textfield",key="answer",label="Answer",input=true},
            new {type="file",key="proof",label="Proof",input=true}}});
        var draft=await operations.CreateAsync("Test",schema);
        var versionId = draft.Versions.Single().Id;
        var assignments = (ISurveyAssignmentClient)operations;
        foreach (var recipient in new[] { "101", "202" })
            await assignments.AssignAsync(draft.Id, versionId, recipient, null, null);
        return await operations.PublishAsync(draft.Id, versionId, draft.Revision);
    });
    app.MapGet("/test-report/{id:guid}/{v:guid}",async (Guid id,Guid v,ISurveyOperations ops)=>await ops.GetResponsesAsync(id,v));
    await app.StartAsync();
    return app;
}

static ClaimsPrincipal Principal(string id)
{
    var identity=new ClaimsIdentity("test");
    if(id!="missing") identity.AddClaim(new(ClaimTypes.NameIdentifier,id));
    if(id=="duplicate") identity.AddClaim(new(ClaimTypes.NameIdentifier,"other"));
    if(id=="foreign") identity.AddClaim(new("application_id",Guid.NewGuid().ToString()));
    if(id=="202") identity.AddClaim(new(ClaimTypes.Role,"Participant"));
    else if(id!="denied") identity.AddClaim(new("permission","survey.respond"));
    if(id=="admin")
    {
        identity.AddClaim(new("permission","survey.manage"));
        identity.AddClaim(new(ClaimTypes.Role,"SurveyAdministrator"));
    }
    return new(identity);
}
static async Task<HttpClient> Login(WebApplication app,string id)
{
    var http=app.GetTestClient();
    http.BaseAddress=new Uri("https://localhost/");
    using var login=await http.GetAsync("test-login/"+id);
    http.DefaultRequestHeaders.Add("Cookie",login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
    return http;
}

await using var local=await Host();
Expect(local.Services.GetService<SurveyClient>()==null,"no HTTP SurveyClient in local mode");
await using var remote=await Host(local.GetTestServer());
foreach(var app in new[]{local,remote})
{
    Console.WriteLine(app==local?"Local":"Remote");
    using var admin=await Login(app,"admin");
    using var created=await admin.PostAsync("test-create",null);
    created.EnsureSuccessStatusCode();
    var survey=(await created.Content.ReadFromJsonAsync<SurveyDetails>())!;
    var version=survey.Versions.Single().Id;
    var url=$"survey-response/{survey.Id}";
    var submit=$"{url}/versions/{version}";
    Expect(survey.ApplicationId==application,"server-owned application");
    Expect((await admin.GetAsync("survey-builder")).IsSuccessStatusCode,"MVC index");
    using (var unassigned = await Login(app, "203"))
        Expect((await unassigned.GetAsync(url)).StatusCode == HttpStatusCode.NotFound, "reject unassigned respondent");
    using (var grants = await admin.GetAsync($"survey-builder/{survey.Id}/versions/{version}/assignments"))
        Expect(grants.IsSuccessStatusCode && (await grants.Content.ReadAsStringAsync()).Contains("101"), "scoped recipients in MVC");
    foreach(var subject in new[]{"missing","duplicate","foreign","denied"})
    {
        using var denied=await Login(app,subject);
        Expect((await denied.GetAsync(url)).StatusCode==HttpStatusCode.Forbidden,"reject "+subject);
    }
    foreach(var user in new[]{"101","202"})
    {
        using var http=await Login(app,user);
        http.DefaultRequestHeaders.Add("X-User-Id","spoof");
        Expect((await http.GetAsync(url)).IsSuccessStatusCode,"read "+user);
        Expect((await http.PostAsJsonAsync(submit,new {answers=new {answer=user}})).StatusCode==HttpStatusCode.BadRequest,"missing CSRF");
        using var csrf=await http.GetAsync("survey-response/csrf");
        var token=(await csrf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var session=http.DefaultRequestHeaders.GetValues("Cookie").Single();
        http.DefaultRequestHeaders.Remove("Cookie");
        http.DefaultRequestHeaders.Add("Cookie",session+"; "+csrf.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        var proof = await attachments.VerifyAsync(http, survey.Id, version);
        var body = new { answers = new { answer = user, proof }, userId = "spoof" };
        http.DefaultRequestHeaders.Add("RequestVerificationToken",token);
        using var result=await http.PostAsJsonAsync(submit,body);
        result.EnsureSuccessStatusCode();
        Expect((await http.PostAsJsonAsync(submit,body)).IsSuccessStatusCode,"retry "+user);
        var mine = await http.GetFromJsonAsync<SurveyBuilder.Client.SurveyResponse>(submit + "/mine");
        using var blocked = await http.DeleteAsync($"{submit}/files/{proof}");
        Expect(blocked.StatusCode == HttpStatusCode.Conflict, "bound file retained " + user);
        Expect(mine?.SubjectId == user && mine.Answers.GetProperty("answer").GetString() == user, "my response "+user);
        var catalog = await http.GetFromJsonAsync<SurveyListItem[]>("survey-response/available");
        Expect(catalog!.Any(i => i.Id == survey.Id), "assigned list "+user);
    }
    var page=await admin.GetFromJsonAsync<SurveyBuilder.Client.ResponsePage>($"test-report/{survey.Id}/{version}");
    Expect(page!.Total==2 && page.Items.Select(i=>i.SubjectId).Order().SequenceEqual(new[]{"101","202"}),"independent subjects");
}

using (var raw=local.GetTestClient())
{
    raw.BaseAddress=new Uri("https://localhost/");
    raw.DefaultRequestHeaders.Authorization=new("Bearer","admin");
    using var missing=await raw.PostAsJsonAsync("survey-service/api/management/surveys/",new {});
    Expect(missing.StatusCode==HttpStatusCode.BadRequest,"remote write requires API antiforgery token");
    using var csrf=await raw.GetAsync("survey-service/session/antiforgery");
    var pair=await csrf.Content.ReadFromJsonAsync<JsonElement>();
    raw.DefaultRequestHeaders.Add("Cookie",csrf.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
    raw.DefaultRequestHeaders.Add("RequestVerificationToken",pair.GetProperty("token").GetString());
    raw.DefaultRequestHeaders.Authorization=new("Bearer","101");
    using var wrong=await raw.PostAsJsonAsync($"survey-service/api/surveys/{Guid.NewGuid()}/versions/{Guid.NewGuid()}/responses",new {answers=new{}});
    Expect(wrong.StatusCode==HttpStatusCode.BadRequest,"remote token cannot cross users");
}
foreach(var app in new[]{local,remote})
{
    using var admin=await Login(app,"admin");
    using var edit=await admin.GetAsync("survey-builder/edit");
    edit.EnsureSuccessStatusCode();
    var html=await edit.Content.ReadAsStringAsync();
    var token=System.Text.RegularExpressions.Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
    var session=admin.DefaultRequestHeaders.GetValues("Cookie").Single();
    admin.DefaultRequestHeaders.Remove("Cookie");
    admin.DefaultRequestHeaders.Add("Cookie",session+"; "+edit.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
    var form=new Dictionary<string,string> {
        ["Title"]="Portal",["command"]="publish",["Fields[0].Key"]="question",
        ["Fields[0].Type"]="textfield",["Fields[0].Label"]="Question" };
    using var invalid=await admin.PostAsync("survey-builder/editor",new FormUrlEncodedContent(form));
    Expect(invalid.StatusCode==HttpStatusCode.BadRequest,"reject unprotected MVC publish");
    form["__RequestVerificationToken"]=token;
    using var published=await admin.PostAsync("survey-builder/editor",new FormUrlEncodedContent(form));
    Expect(published.StatusCode==HttpStatusCode.Redirect && published.Headers.Location!=null,"MVC publish with CSRF");
}
