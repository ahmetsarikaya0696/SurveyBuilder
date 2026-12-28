using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Blazor;
using SurveyBuilder.Client;

using var context = new TestContext();
var transport = new TestTransport();
context.Services.AddSingleton<ISurveyRespondentClient>(new SurveyClient(new HttpClient(transport) { BaseAddress = new Uri("https://central.invalid/") }, new TokenProvider()));
var id = Guid.NewGuid();
var callbacks = 0;
var component = context.RenderComponent<SurveyForm>(p => p.Add(x => x.SurveyId, id).Add(x => x.OnCompleted, _ => callbacks++));
component.WaitForAssertion(() => Equal(false, component.Find("button").HasAttribute("disabled")));
Equal(false, component.Find("section > fieldset").HasAttribute("disabled"));
Equal("false", component.Find("section").GetAttribute("aria-busy"));
component.Find("button").Click();
component.WaitForAssertion(() => { Equal(1, callbacks); Equal(true, component.Find("button").HasAttribute("disabled")); });
Equal(1, transport.Posts);
Console.WriteLine("PASS published survey loads, submits once and invokes completion callback");
var second = Guid.NewGuid();
transport.FailSubmission = true;
component.SetParametersAndRender(p => p.Add(x => x.SurveyId, second));
component.WaitForAssertion(() => Equal(false, component.Find("button").HasAttribute("disabled")));
component.Find("button").Click();
component.WaitForAssertion(() =>
{
    if (!component.Markup.Contains("Zorunlu alanları")) throw new Exception("Validation error not shown.");
    Equal(false, component.Find("button").HasAttribute("disabled"));
});
Equal(1, callbacks);
Console.WriteLine("PASS parameter change loads new survey and validation failure allows retry");
transport.FailSubmission = false;
transport.Schema = JsonSerializer.SerializeToElement(new
{
    display = "form", components = new object[] {
        new { type = "radio", key = "choice", label = "Seçim", input = true, values = new[] { new { value = "yes", label = "Evet" }, new { value = "no", label = "Hayır" } }, validate = new { required = true } },
        new { type = "container", key = "group", label = "Grup", hideLabel = true, input = true, tree = true, components = new object[] {
            new { type = "textarea", key = "comment", label = "Açıklama", input = true, validate = new { required = true, maxLength = 20 }, conditional = new { show = true, when = "choice", eq = "no" } },
            new { type = "selectboxes", key = "features", label = "Özellikler", input = true, values = new[] { new { value = "a", label = "A" }, new { value = "b", label = "B" } } }
        } }
    }
});
component.SetParametersAndRender(p => p.Add(x => x.SurveyId, Guid.NewGuid()));
component.WaitForAssertion(() => Equal(2, component.FindAll("input[type=radio]").Count));
var postsBeforeValidation = transport.Posts;
component.Find("section > fieldset > button").Click();
Equal(postsBeforeValidation, transport.Posts);
component.Find("input[value=no]").Change("no");
component.Find("textarea").Input("Koşullu cevap");
component.Find("input[type=checkbox]").Change(true);
component.Find("input[value=yes]").Change("yes");
Equal(0, component.FindAll("textarea").Count);
component.Find("section > fieldset > button").Click();
component.WaitForAssertion(() => Equal(postsBeforeValidation + 1, transport.Posts));
var submitted = transport.LastAnswers;
Equal("yes", submitted.GetProperty("choice").GetString());
Equal(JsonValueKind.Null, submitted.GetProperty("group").GetProperty("comment").ValueKind);
Equal(true, submitted.GetProperty("group").GetProperty("features").GetProperty("a").GetBoolean());
Console.WriteLine("PASS native controls enforce required answers, render nested choices and remove hidden comments");
transport.RuleRejection = true;
component.SetParametersAndRender(p => p.Add(x => x.SurveyId, Guid.NewGuid()));
component.WaitForAssertion(() => Equal(2, component.FindAll("input[type=radio]").Count));
component.Find("input[value=yes]").Change("yes");
component.Find("section > fieldset > button").Click();
component.WaitForAssertion(() => Equal(true, component.Find("[role=alert]").TextContent.Contains("choice Kural iletisi")));
component.Find("input[value=no]").Change("no");
Equal(0, component.FindAll("[role=alert]").Count);
Console.WriteLine("PASS respondent sees rule field and message and can correct the rejected answer");
Equal("Grup", component.Find("legend.survey-visually-hidden").TextContent);
transport.RuleRejection = false;
transport.NextFailure = new TaskCanceledException("load timeout");
component.SetParametersAndRender(p => p.Add(x => x.SurveyId, Guid.NewGuid()));
component.WaitForAssertion(() => Equal(true, component.Find("[role=status]").TextContent.Contains("zaman aşımı")));
component.FindAll("button").Single(b => b.TextContent == "Tekrar yükle").Click();
component.WaitForAssertion(() => Equal(2, component.FindAll("input[type=radio]").Count));
component.Find("input[value=no]").Change("no");
component.Find("textarea").Input("Keep my text");
foreach (var failure in new Exception[] { new TaskCanceledException(), new InvalidOperationException(), new JsonException() })
{
    transport.NextFailure = failure;
    component.Find("section > fieldset > button").Click();
    component.WaitForAssertion(() => Equal(false, component.Find("section > fieldset > button").HasAttribute("disabled")));
    Equal(true, component.Find("[role=status]").TextContent.Length > 0);
}
component.Find("section > fieldset > button").Click();
component.WaitForAssertion(() => Equal(true, component.Find("section > fieldset > button").HasAttribute("disabled")));
Equal("Keep my text", transport.LastAnswers.GetProperty("group").GetProperty("comment").GetString());
Console.WriteLine("PASS timeouts, expired credentials and invalid responses retain answers and permit retry");
transport.Schema = JsonSerializer.SerializeToElement(new
{
    display = "form", components = new object[] {
        new { type = "container", input = true, tree = true, key = "group", label = "Grup", components = new[] {
            new { type = "selectboxes", input = true, key = "channels", label = "Kanallar", help = "Son 30 günü düşünün.",
                values = new[] { "email", "office", "phone", "none" }.Select(value => new { value, label = value == "none" ? "Hiçbiri" : value }),
                validate = new { minSelections = 2, maxSelections = 2, exclusiveValue = "none" } }
        } },
        new { type = "textfield", input = true, key = "name", label = "Ofis", help = "İl & ilçe yazın.",
            conditional = new { show = true, when = "group.channels", eq = "office" } }
    }
});
component.SetParametersAndRender(p => p.Add(x => x.SurveyId, Guid.NewGuid()));
component.WaitForAssertion(() => Equal(4, component.FindAll("input[type=checkbox]").Count));
var hintId = component.Find("fieldset[aria-describedby]").GetAttribute("aria-describedby");
var hint = component.Find("#" + hintId).TextContent;
Equal(true, hint.Contains("Son 30 günü") && hint.Contains("Tam 2 seçenek") && hint.Contains("Hiçbiri") && hint.Contains("boş bırakabilirsiniz"));
var beforeChoices = transport.Posts;
component.Find("input[id$='-office']").Change(true);
var inputHelp = component.Find("input[type=text]").GetAttribute("aria-describedby");
Equal("İl & ilçe yazın.", component.Find("#" + inputHelp).TextContent);
component.Find("section > fieldset > button").Click();
Equal(beforeChoices, transport.Posts);
Equal(true, component.Find("[role=status]").TextContent.Contains("En az 2"));
component.Find("input[type=text]").Input("Ankara");
component.Find("input[id$='-email']").Change(true);
Equal(true, component.Find("input[id$='-phone']").HasAttribute("disabled"));
Equal(false, component.Find("input[id$='-none']").HasAttribute("disabled"));
Equal(true, component.Find("#" + hintId).TextContent.Contains("2 seçenek işaretlendi"));
component.Find("input[id$='-none']").Change(true);
Equal(0, component.FindAll("input[type=text]").Count);
Equal(1, component.FindAll("input[checked]").Count);
Equal(false, component.Find("input[id$='-phone']").HasAttribute("disabled"));
component.Find("input[id$='-office']").Change(true);
Equal(false, component.Find("input[id$='-none']").HasAttribute("checked"));
Equal("", component.Find("input[type=text]").GetAttribute("value") ?? "");
component.Find("input[id$='-none']").Change(true);
component.Find("section > fieldset > button").Click();
component.WaitForAssertion(() => Equal(beforeChoices + 1, transport.Posts));
var selected = transport.LastAnswers.GetProperty("group").GetProperty("channels");
Equal("none", selected.EnumerateObject().Single().Name);
Equal(true, selected.GetProperty("none").GetBoolean());
Equal(JsonValueKind.Null, transport.LastAnswers.GetProperty("name").ValueKind);
Console.WriteLine("PASS accessible hints, live limits, exclusive choices and conditional cleanup in a nested group");

var choiceState = new SurveyAnswers(transport.Schema);
foreach (var key in new[] { "email", "office", "phone" }) choiceState.SetChoice("group.channels", key, true);
Equal(false, choiceState.Selected("group.channels", "phone"));
choiceState.Validate();
choiceState.SetChoice("group.channels", "none", true);
choiceState.Validate();
Equal(false, choiceState.Selected("group.channels", "email"));
choiceState.SetChoice("group.channels", "phone", true);
Equal(false, choiceState.Selected("group.channels", "none"));
Equal(true, choiceState.Selected("group.channels", "phone"));
Console.WriteLine("PASS custom checkbox callbacks respect limits and switch both ways");
component.Dispose();
using (var resumeContext = new TestContext())
{
    var draft = new DraftTransport();
    resumeContext.Services.AddSingleton<ISurveyRespondentClient>(draft);
    var formId = Guid.NewGuid();
    IRenderedComponent<SurveyForm> Render() => resumeContext.RenderComponent<SurveyForm>(p =>
        p.Add(x => x.SurveyId, formId).Add(x => x.QuestionsPerStep, 1).Add(x => x.SaveProgress, true));
    var page = Render();
    page.FindAll("button").Single(b => b.TextContent == "İleri").Click();
    Equal(0, draft.Saves);
    page.Find("input").Input("İlk cevap");
    page.FindAll("button").Single(b => b.TextContent == "İleri").Click();
    page.WaitForAssertion(() => Equal(1, draft.Saves));
    page.Dispose();
    var resumed = Render();
    resumed.WaitForAssertion(() => Equal(true, resumed.Markup.Contains("2 / 2")));
    resumed.FindAll("button").Single(b => b.TextContent == "Geri").Click();
    Equal("İlk cevap", resumed.Find("input").GetAttribute("value"));
    draft.Conflict = true;
    resumed.FindAll("button").Single(b => b.TextContent == "İleri").Click();
    resumed.WaitForAssertion(() => Equal(true, resumed.Markup.Contains("güncel kaydı yükle")));
    Console.WriteLine("PASS step validation, save, resume and stale-tab conflict");
}
if (context.JSInterop.Invocations.Count != 0) throw new Exception("Native renderer invoked JavaScript.");
Console.WriteLine("PASS native renderer never invokes JavaScript");
RuleEditorChecks.Run();
RunnerChecks.Run();
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
sealed class TokenProvider : ISurveyAccessTokenProvider { public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) => ValueTask.FromResult("test-token"); }
sealed class TestTransport : HttpMessageHandler
{
    public Exception? NextFailure { get; set; }
    public bool RuleRejection { get; set; }
    public int Posts { get; private set; }
    public bool FailSubmission { get; set; }
    public JsonElement Schema { get; set; } = JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() });
    public JsonElement LastAnswers { get; private set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (NextFailure is { } error) { NextFailure = null; throw error; }
        if (request.Method == HttpMethod.Get)
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new SurveyVersion(Guid.NewGuid(), 1, "Anket", Schema, SurveyStatus.Published, DateTimeOffset.UtcNow)) };
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        LastAnswers = body.RootElement.GetProperty("answers").Clone();
        Posts++;
        if (RuleRejection) return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
            { Content = JsonContent.Create(new { issues = new[] { new AnswerIssue("choice", "Kural iletisi") } }) };
        return new HttpResponseMessage(FailSubmission ? HttpStatusCode.BadRequest : HttpStatusCode.OK) { Content = JsonContent.Create(new SurveyReceipt(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow)) };
    }
}

sealed class DraftTransport : ISurveyDraftClient
{
    private readonly Guid version = Guid.NewGuid();
    private SurveyProgress? progress;
    public bool Conflict { get; set; }
    public int Saves { get; private set; }
    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(new SurveyVersion(version, 1, "Test", JsonSerializer.SerializeToElement(new {
            display = "form", components = new[] { "first", "second" }.Select(key => new {
                key, label = key, type = "textfield", input = true, validate = new { required = true }
            }) }), SurveyStatus.Published, DateTimeOffset.UtcNow));
    public Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, CancellationToken ct) =>
        Task.FromResult(progress ?? new SurveyProgress(version, null, null, JsonSerializer.SerializeToElement(new {}), null));
    public Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, SaveSurveyStep step, CancellationToken ct)
    {
        if (Conflict) throw new SurveyApiException(HttpStatusCode.Conflict);
        Saves++;
        progress = new(version, Guid.NewGuid(), "second", step.Answers, null);
        return Task.FromResult(progress);
    }
    public Task<SurveyReceipt> SubmitDraftAsync(Guid id, Guid versionId, JsonElement answers, Guid? revision, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken ct) =>
        throw new NotSupportedException();
}
