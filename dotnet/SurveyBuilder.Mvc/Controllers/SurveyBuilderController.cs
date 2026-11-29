using System.Text.Json;
using SurveyBuilder.Mvc.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

/// <summary>Cookie-authenticated BFF. The host's token provider handles central API delegation.</summary>
[Authorize(Policy = "SurveyBuilderAdmin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-builder")]
public sealed class SurveyBuilderController(SurveyClient client) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View("~/Views/SurveyBuilder/Index.cshtml", await client.ListAsync(cancellationToken: cancellationToken));

    [HttpGet("edit/{id:guid?}")]
    public async Task<IActionResult> Edit(Guid? id, CancellationToken cancellationToken)
    {
        SurveyDetails? survey = id.HasValue ? await client.GetAsync(id.Value, cancellationToken) : null;
        return View("~/Views/SurveyBuilder/Edit.cshtml", SurveyEditor.From(survey));
    }

    [HttpPost("editor")]
    [RequestSizeLimit(524288)]
    [RequestFormLimits(ValueCountLimit = 4096)]
    public async Task<IActionResult> Editor([FromForm] SurveyEditor model, string command, CancellationToken cancellationToken)
    {
        try
        {
            if (model.Fields.Count > 200) throw new ArgumentException("En fazla 200 alan olabilir.");
            if (string.IsNullOrEmpty(command)) return BadRequest();
            if (command == "add")
            {
                var key = "question" + Guid.NewGuid().ToString("N")[..8];
                model.Fields.Add(new() { Key = key }); ModelState.Clear();
            }
            else if (command == "template") { model.ApplyTemplate(); ModelState.Clear(); }
            else if (command.StartsWith("remove:") || command.StartsWith("up:") || command.StartsWith("down:"))
            {
                if (!int.TryParse(command.Split(':')[1], out var index) || index < 0 || index >= model.Fields.Count) return BadRequest();
                if (command.StartsWith("remove:")) model.Remove(index);
                else { var target = index + (command.StartsWith("up:") ? -1 : 1); if (target >= 0 && target < model.Fields.Count) (model.Fields[index], model.Fields[target]) = (model.Fields[target], model.Fields[index]); }
                ModelState.Clear();
            }
            else if (command is "revision" or "close")
            {
                if (!model.Id.HasValue) return BadRequest();
                var result = command == "revision" ? await client.StartRevisionAsync(model.Id.Value, model.Revision, cancellationToken)
                    : await client.CloseAsync(model.Id.Value, model.VersionId, model.Revision, cancellationToken);
                return RedirectToAction(nameof(Edit), new { id = result.Id });
            }
            else if (command is "save" or "publish" or "preview")
            {
                if (!ModelState.IsValid) return View("~/Views/SurveyBuilder/Edit.cshtml", model);
                var schema = model.Schema();
                if (command == "preview") model.Preview = true;
                else
                {
                    var saved = model.Id.HasValue ? await client.EditAsync(model.Id.Value, model.VersionId, model.Revision, model.Title, schema, cancellationToken)
                        : await client.CreateAsync(model.Title, schema, cancellationToken);
                    model.Id = saved.Id; model.VersionId = saved.Versions.Last().Id; model.Revision = saved.Revision;
                    if (command == "publish") await client.PublishAsync(saved.Id, model.VersionId, saved.Revision, cancellationToken);
                    return RedirectToAction(nameof(Edit), new { id = saved.Id });
                }
            }
            else return BadRequest();
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); }
        catch (SurveyApiException e) when (e.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
        { ModelState.AddModelError("", "Anket yayımlanamadı. Taslağın kurallarını güncel şemayla validasyon editöründe derleyip düzeltin."); }
        catch (HttpRequestException) { ModelState.AddModelError("", "İşlem tamamlanamadı. Yetkiyi, bağlantıyı ve güncel sürümü kontrol edin. Girdiğiniz alanlar korunuyor."); }
        return View("~/Views/SurveyBuilder/Edit.cshtml", model);
    }

    [HttpGet("report/{id:guid}/{versionId:guid}")]
    public async Task<IActionResult> Report(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default)
    {
        var stats = await client.GetStatisticsAsync(id, versionId, cancellationToken);
        var page = await client.GetResponsesAsync(id, versionId, skip, cancellationToken);
        return View("~/Views/SurveyBuilder/Report.cshtml", new SurveyReport(id, versionId, skip, stats, page));
    }

    [HttpGet("report/{id:guid}/{versionId:guid}/csv")]
    public async Task<IActionResult> Csv(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default) =>
        File(await client.GetResponsesCsvAsync(id, versionId, skip, cancellationToken), "text/csv; charset=utf-8", "survey-responses.csv");

    [HttpPost("save")]
    [RequestSizeLimit(307200)]
    public Task<IActionResult> Save([FromBody] SaveDraft request, CancellationToken cancellationToken) => Execute(async () =>
        request.Id.HasValue
            ? await client.EditAsync(request.Id.Value, request.VersionId, request.Revision, request.Title, request.Schema, cancellationToken)
            : await client.CreateAsync(request.Title, request.Schema, cancellationToken));

    [HttpPost("publish")]
    public Task<IActionResult> Publish([FromBody] VersionCommand request, CancellationToken cancellationToken) =>
        Execute(() => client.PublishAsync(request.Id, request.VersionId, request.Revision, cancellationToken));

    [HttpPost("revision")]
    public Task<IActionResult> Revision([FromBody] VersionCommand request, CancellationToken cancellationToken) =>
        Execute(() => client.StartRevisionAsync(request.Id, request.Revision, cancellationToken));

    [HttpPost("close")]
    public Task<IActionResult> Close([FromBody] VersionCommand request, CancellationToken cancellationToken) =>
        Execute(() => client.CloseAsync(request.Id, request.VersionId, request.Revision, cancellationToken));

    private async Task<IActionResult> Execute(Func<Task<SurveyDetails>> action)
    {
        try { return Ok(await action()); }
        catch (SurveyApiException exception)
        {
            return Problem(statusCode: (int)exception.StatusCode!.Value, title: "İşlem tamamlanamadı. Yetkiyi, alanları ve güncel sürümü kontrol edin; taslağınız bu ekranda korunuyor.");
        }
    }
}
public sealed record SaveDraft(Guid? Id, Guid VersionId, Guid Revision, string Title, JsonElement Schema);
public sealed record VersionCommand(Guid Id, Guid VersionId, Guid Revision);

public sealed record SurveyReport(Guid Id, Guid VersionId, int Skip, SurveyStatistics Statistics, ResponsePage Page);
