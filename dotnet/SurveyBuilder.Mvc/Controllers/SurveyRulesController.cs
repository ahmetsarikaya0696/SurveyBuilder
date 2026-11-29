using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc.Rules;

namespace SurveyBuilder.Mvc.Controllers;

[Authorize(Policy = "SurveyRuleDeveloper")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-builder")]
public sealed class SurveyRulesController(SurveyClient client) : Controller
{
    [HttpGet("rules")]
    public async Task<IActionResult> Index(int skip = 0, CancellationToken ct = default)
    {
        if (skip < 0) return BadRequest();
        try { return View(new RuleDirectory(await client.ListRuleSurveysAsync(skip, ct), skip)); }
        catch (SurveyApiException e) { return StatusCode((int)e.StatusCode!.Value); }
    }

    [HttpGet("{id:guid}/rules")]
    public async Task<IActionResult> Versions(Guid id, CancellationToken ct)
    {
        try { return View(new RuleVersionList(id, await client.ListRuleVersionsAsync(id, ct))); }
        catch (SurveyApiException e) { return StatusCode((int)e.StatusCode!.Value); }
    }

    [HttpGet("{id:guid}/versions/{versionId:guid}/rules")]
    public async Task<IActionResult> Edit(Guid id, Guid versionId, CancellationToken ct)
    {
        try
        {
            var document = await client.GetRulesAsync(id, versionId, ct);
            var source = document.Editable && document.Source.Length == 0 ? RuleText.Starter : document.Source;
            return View(new RuleWorkspace(id, versionId, document.Revision, document, source, RuleWorkspace.SampleTemplate(document.Fields), null, null));
        }
        catch (SurveyApiException e) { return StatusCode((int)e.StatusCode!.Value); }
    }

    [HttpPost("{id:guid}/versions/{versionId:guid}/rules")]
    [RequestSizeLimit(600 * 1024)]
    public async Task<IActionResult> Apply(Guid id, Guid versionId, Guid revision, string? source,
        string? sample, string actionName, CancellationToken ct)
    {
        if (actionName is not ("check" or "test" or "save") || revision == Guid.Empty ||
            !Request.HasFormContentType || !(await Request.ReadFormAsync(ct)).ContainsKey("source")) return BadRequest();
        source ??= "";
        sample ??= "";
        if (source.Length > RuleFeedback.MaxSourceLength || sample.Length > 64 * 1024) return BadRequest();

        RuleDocument doc;
        try { doc = await client.GetRulesAsync(id, versionId, ct); }
        catch (SurveyApiException e) { return StatusCode((int)e.StatusCode!.Value); }

        var page = new RuleWorkspace(id, versionId, revision, doc, source, sample, null, null);
        try
        {
            JsonElement? answers = null;
            if (actionName == "test")
            {
                using var parsed = JsonDocument.Parse(sample);
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    return View("Edit", page with { Status = "Örnek cevap bir JSON nesnesi olmalı." });
                answers = parsed.RootElement.Clone();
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
        catch (JsonException error)
        {
            return View("Edit", page with { Status = $"Örnek JSON geçersiz (satır {error.LineNumber + 1}, UTF-8 bayt {error.BytePositionInLine + 1})." });
        }
        catch (SurveyApiException e) when (e.StatusCode == HttpStatusCode.Conflict)
        {
            Response.StatusCode = 409;
            return View("Edit", page with { Conflict = true, Status = "Sürüm değişti. Kodunuzu kopyalayıp güncel sürümü açın." });
        }
        catch (SurveyApiException e) when (e.StatusCode == HttpStatusCode.RequestEntityTooLarge)
        {
            Response.StatusCode = 413;
            return View("Edit", page with { Status = "İstek boyut sınırını aştı. Kodu veya örnek cevabı kısaltın." });
        }
        catch (HttpRequestException e) when (e.StatusCode is null or HttpStatusCode.ServiceUnavailable)
        {
            Response.StatusCode = 503;
            return View("Edit", page with { Status = "Validasyon işçisine ulaşılamadı. Kodunuz bu ekranda korunuyor." });
        }
        catch (SurveyApiException e) { return StatusCode((int)e.StatusCode!.Value); }
    }
}
