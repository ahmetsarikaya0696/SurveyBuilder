using SurveyBuilder.Client;
using SurveyBuilder.Mvc;
using System.Security.Claims;
using System.Net;

foreach(var invalid in new[]{"../a","//example.org","https://a","a?b","a%2fb","survey-platform","survey-response/x","{slug}"})
    if(new SurveyRoutes{Builder=invalid}.Valid()) throw new Exception(invalid);

foreach(var custom in new[]{false,true})
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    var routes = new SurveyRoutes();
    if(custom)
    {
        builder.Configuration["Survey:Ui:ThemeMode"]="Host";
        builder.Configuration["Survey:Ui:Classes:Input"]="host-field";
        builder.Configuration["Survey:Routes:Builder"]=routes.Builder="kurum/anket";
        builder.Configuration["Survey:Routes:Response"]=routes.Response="kurum/cevap";
        builder.Configuration["Survey:Routes:Platform"]=routes.Platform="kurum/rapor";
    }
    builder.Services.AddSurveyBuilderMvc();
    builder.Services.AddSurveyBffClient(new Uri("https://sample.invalid/portal/"));
    var probe = new Probe();
    builder.Services.AddHttpClient(nameof(SurveyBffClient)).ConfigurePrimaryHttpMessageHandler(()=>probe);
    builder.Services.AddAuthentication("Test").AddCookie("Test",o=>o.Events.OnRedirectToLogin=c=>{c.Response.StatusCode=401;return Task.CompletedTask;});
    builder.Services.AddTransient(_=>new SurveyClient(new HttpClient(new Stub()){BaseAddress=new Uri("https://test.invalid")},new Tokens()));
    await using var app=builder.Build();
    app.UsePathBase("/portal");
    app.UseRouting();
    app.UseAuthentication();
    app.Use(async (ctx,next)=>{
        if(ctx.Request.Headers.ContainsKey("TestAdmin"))
            ctx.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Role,"SurveyAdministrator")},"Test"));
        await next();
    });
    app.UseAuthorization();
    app.MapControllers();
    app.MapStaticAssets();
    app.MapBlazorHub();
    await app.StartAsync();
    var bff = app.Services.GetRequiredService<SurveyBffClient>();
    var id = Guid.NewGuid();
    var version = Guid.NewGuid();
    await bff.GetPublishedAsync(id);
    await bff.SubmitAsync(id, version, System.Text.Json.JsonSerializer.SerializeToElement(new {}));
    var prefix = "/portal/" + routes.Response;
    if (!probe.Paths.SequenceEqual(new[]{prefix+"/"+id,prefix+"/csrf",prefix+"/"+id+"/versions/"+version}))
        throw new Exception("BFF URL mismatch");
    Console.WriteLine($"PASS {prefix} BFF read, CSRF and submission");
    using var http=new HttpClient{BaseAddress=new Uri(app.Urls.Single()+"/portal/")};
    foreach(var url in new[]{routes.Builder,routes.Builder+"/rules",routes.Platform,routes.Response+"/csrf"})
        if((await http.GetAsync(url)).StatusCode!=HttpStatusCode.Unauthorized) throw new Exception(url);
    if(custom && (await http.GetAsync("survey-builder")).StatusCode!=HttpStatusCode.NotFound)throw new Exception("Old URL still active");
    http.DefaultRequestHeaders.Add("TestAdmin","true");
    var html=await http.GetStringAsync(routes.Builder);
    if(!html.Contains("/portal/"+routes.Builder+"/edit"))throw new Exception(html);
    var edit=await http.GetStringAsync(routes.Builder+"/edit");
    if(edit.Contains("host-layout")!=custom || edit.Contains("host-field")!=custom || edit.Contains("rules.css")==custom || edit.Split("<!doctype").Length!=2) throw new Exception(edit);
    foreach(var asset in new[]{"_content/SurveyBuilder.Mvc/rules.css","_framework/blazor.server.js"}) { var res=await http.GetAsync(asset); Console.WriteLine($"{asset} {res.StatusCode} {res.Content.Headers.ContentType}"); res.EnsureSuccessStatusCode(); }
    if(!edit.Contains("/portal/"+routes.Builder+"/editor"))throw new Exception("Editor action");
    Console.WriteLine($"PASS {routes.Builder} links, form, policies and PathBase");
    await app.StopAsync();
}
sealed class Tokens:ISurveyAccessTokenProvider
{
    public ValueTask<string> GetAccessTokenAsync(CancellationToken ct)=>ValueTask.FromResult("test");
}
sealed class Stub:HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)=>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("[]")});
}

sealed class Probe:HttpMessageHandler
{
    public List<string> Paths { get; } = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
    {
        Paths.Add(r.RequestUri!.AbsolutePath);
        if (r.Method == HttpMethod.Post && !r.Headers.Contains("RequestVerificationToken"))
            throw new Exception("Missing CSRF header");
        var body = Paths.Last().EndsWith("/csrf") ? """{"token":"test"}""" : "{}";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)});
    }
}

