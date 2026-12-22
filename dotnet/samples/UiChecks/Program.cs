using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Mvc;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc.Rules;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5187");
builder.Services.AddSurveyBuilderMvc();
builder.Services.AddSingleton<ISurveyRespondentClient, FakeClient>();
builder.Services.Configure<SurveyUiOptions>(o =>
{
    o.ThemeMode = SurveyThemeMode.Host;
    o.Classes.Input = "host-control";
});
var app = builder.Build();
app.UsePathBase("/portal");
app.UseRouting();
app.MapControllers();
app.MapBlazorHub();
app.MapStaticAssets();
app.Run();

public sealed class DemoController : Controller
{
    [HttpGet("editor")]
    public IActionResult Editor() => View("~/Views/SurveyRules/Edit.cshtml",
        new RuleWorkspace(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new RuleDocument(Guid.NewGuid(), 1, "Test", true, "", [new RuleField("answer","string?","Answer")]),
            "", "{}", null, null));

    [HttpGet("form")]
    public IActionResult FormPage() => View("~/Views/Form.cshtml");
}

sealed class FakeClient : ISurveyRespondentClient
{
    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken token = default) =>
        Task.FromResult(new SurveyVersion(id, 1, "Demo", JsonSerializer.SerializeToElement(new {
            display="form", components=new[]{"first","last"}.Select(key=>new {type="textfield",key,label=key,input=true})
        }), SurveyStatus.Published, null));

    public Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken token = default)
    {
        if (answers.GetProperty("first").GetString() != "A" || answers.GetProperty("last").GetString() != "B")
            throw new ArgumentException("Expected A and B");
        return Task.FromResult(new SurveyReceipt(Guid.NewGuid(),versionId,DateTimeOffset.UtcNow));
    }
}
