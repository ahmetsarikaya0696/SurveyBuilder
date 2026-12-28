using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc.Rules;

namespace SurveyBuilder.Mvc.Controllers;

// Bu filtre doğrudan URL ve form isteklerinde de model bağlamadan önce çalışır.
internal sealed class DeveloperEditorFilter(IOptions<SurveyUiOptions> options) : IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (!options.Value.EnableDeveloperEditor) context.Result = new NotFoundResult();
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}

[Authorize(Policy = Registration.RuleDeveloperPolicy)]
[TypeFilter<DeveloperEditorFilter>]
[AutoValidateAntiforgeryToken]
[SurveyRequestErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-builder")]
public sealed class SurveyRulesController(ISurveyOperations client) : Controller
{
    [HttpGet("rules")]
    public async Task<IActionResult> Index(int skip = 0, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        return View(new RuleDirectory(await client.ListRuleSurveysAsync(skip, ct), skip));
    }

    [HttpGet("{id:guid}/rules")]
    public async Task<IActionResult> Versions(Guid id, CancellationToken ct)
    {
        return View(new RuleVersionList(id, await client.ListRuleVersionsAsync(id, ct)));
    }

    [HttpGet("{id:guid}/versions/{versionId:guid}/rules")]
    public async Task<IActionResult> Edit(Guid id, Guid versionId, CancellationToken ct)
    {
        var document = await client.GetRulesAsync(id, versionId, ct);
        var source = document.Editable && document.Source.Length == 0 ? RuleText.Starter : document.Source;
        return View(new RuleWorkspace(id, versionId, document.Revision, document, source, RuleWorkspace.SampleTemplate(document.Fields), null, null));
    }

    [HttpPost("{id:guid}/versions/{versionId:guid}/rules")]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Apply(Guid id, Guid versionId, Guid revision, string? source,
        string? sample, string actionName, CancellationToken ct)
    {
        if (actionName is not ("check" or "test" or "save") || revision == Guid.Empty ||
            !Request.HasFormContentType || !(await Request.ReadFormAsync(ct)).ContainsKey("source")) return BadRequest();
        // HTML formları satır sonlarını CRLF olarak gönderir. Editör uzunluğu LF ile ölçer.
        source = (source ?? "").Replace("\r\n", "\n");
        sample = (sample ?? "").Replace("\r\n", "\n");
        if (source.Length > RuleFeedback.MaxSourceLength || sample.Length > 64 * 1024) return BadRequest();

        RuleWorkspace? page = null;
        try
        {
            var doc = await client.GetRulesAsync(id, versionId, ct);
            page = new RuleWorkspace(id, versionId, revision, doc, source, sample, null, null);
            JsonElement? answers = null;
            if (actionName == "test")
            {
                try
                {
                    using var parsed = JsonDocument.Parse(sample, new JsonDocumentOptions { MaxDepth = 29 });
                    if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                        return View("Edit", page with { Status = "Örnek cevap bir JSON nesnesi olmalı." });
                    answers = parsed.RootElement.Clone();
                }
                catch (JsonException error)
                {
                    return View("Edit", page with { Status = $"Örnek JSON geçersiz (satır {error.LineNumber + 1}, UTF-8 bayt {error.BytePositionInLine + 1})." });
                }
            }
            var edit = new RuleEdit(revision, source, answers);
            var result = actionName == "save"
                ? await client.SaveRulesAsync(id, versionId, edit, ct)
                : await client.CheckRulesAsync(id, versionId, edit, ct);
            var message = result.Diagnostics.Any(d => d.IsError) ? "Validator hatalarını düzeltin."
                : result.Issues.Length > 0 ? "Örnek cevap doğrulamadan geçmedi."
                : actionName switch { "test" => "Örnek cevap doğrulamadan geçti.", "save" => "Taslak kuralları kaydedildi.", _ => "Derleme başarılı." };
            return View("Edit", page with { Revision = result.SavedRevision ?? revision, Status = message, Feedback = result });
        }
        catch (SurveyApiException e) when (page is not null && e.StatusCode == HttpStatusCode.Conflict)
        {
            Response.StatusCode = 409;
            return View("Edit", page with { Conflict = true, Status = "Sürüm değişti. Kodunuzu kopyalayıp güncel sürümü açın." });
        }
        catch (Exception e) when (!ct.IsCancellationRequested &&
            e is HttpRequestException or SurveySessionException or OperationCanceledException or JsonException)
        {
            Response.StatusCode = SurveyRequestErrorsAttribute.StatusFor(e);
            if (page is null || Response.StatusCode is 401 or 403 or 404)
                return View("Recover", new RuleRecovery(id, versionId, source, sample));
            var message = Response.StatusCode switch
            {
                413 => "İstek boyut sınırını aştı. Kodu veya örnek cevabı kısaltın.",
                504 => "İstek zaman aşımına uğradı. Tekrar denemeden önce kayıt durumunu kontrol edin.",
                503 => "Validasyon hizmetine ulaşılamadı. Kodunuz bu ekranda korunuyor.",
                _ => "İşlem tamamlanamadı. Kodunuz ve örnek cevabınız bu ekranda korunuyor."
            };
            return View("Edit", page with { Status = message });
        }
    }
}
