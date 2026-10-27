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
context.JSInterop.Mode = JSRuntimeMode.Loose;
var module = context.JSInterop.SetupModule(_ => true);
module.Mode = JSRuntimeMode.Loose;
module.Setup<JsonElement>("answers", _ => true).SetResult(JsonSerializer.SerializeToElement(new { }));
var id = Guid.NewGuid();
var callbacks = 0;
var component = context.RenderComponent<SurveyForm>(p => p.Add(x => x.SurveyId, id).Add(x => x.OnCompleted, _ => callbacks++));
component.WaitForAssertion(() => Equal(false, component.Find("button").HasAttribute("disabled")));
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
component.Dispose();
if (!module.Invocations.Any(x => x.Identifier == "dispose")) throw new Exception("Renderer was not disposed.");
Console.WriteLine("PASS renderer cleanup is requested on disposal");
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
sealed class TokenProvider : ISurveyAccessTokenProvider { public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) => ValueTask.FromResult("test-token"); }
sealed class TestTransport : HttpMessageHandler
{
    public int Posts { get; private set; }
    public bool FailSubmission { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Get)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new SurveyVersion(Guid.NewGuid(), 1, "Anket", JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() }), SurveyStatus.Published, DateTimeOffset.UtcNow)) });
        Posts++;
        return Task.FromResult(new HttpResponseMessage(FailSubmission ? HttpStatusCode.BadRequest : HttpStatusCode.OK) { Content = JsonContent.Create(new SurveyReceipt(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow)) });
    }
}
