using System.Text.Json;
using SurveyBuilder.Mvc.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

/// <summary>Cookie-authenticated BFF. The host's token provider handles central API delegation.</summary>
[Authorize(Policy = "SurveyBuilderAdmin")]
[AutoValidateAntiforgeryToken]
[SurveyRequestErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-builder")]
public sealed class SurveyBuilderController(ISurveyOperations client) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken, int skip = 0)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        var items = await client.ListAsync(skip, SurveyListPage.Size + 1, cancellationToken);
        return View("~/Views/SurveyBuilder/Index.cshtml", new SurveyListPage(skip, items));
    }

    [HttpGet("edit/{id:guid?}")]
    public async Task<IActionResult> Edit(Guid? id, CancellationToken cancellationToken)
    {
        SurveyDetails? survey = id.HasValue ? await client.GetAsync(id.Value, cancellationToken) : null;
        return View("~/Views/SurveyBuilder/Edit.cshtml", SurveyEditor.From(survey));
    }

    [HttpPost("editor")]
    [RequestSizeLimit(1048576)]
    [RequestFormLimits(ValueCountLimit = 8192)]
    public async Task<IActionResult> Editor([FromForm] SurveyEditor model, string command, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrEmpty(command)) return BadRequest();
            if (model.Fields.Count > 200 || model.Steps.Count > 200) return BadRequest();
            if (model.Id is Guid surveyId)
            {
                var survey = await client.GetAsync(surveyId, cancellationToken);
                model.History = survey.Versions;
                var current = survey.Versions.Last();
                model.Status = current.Status;
                if (model.VersionId != current.Id || model.Revision != survey.Revision)
                {
                    Response.StatusCode = 409;
                    ModelState.AddModelError("", "Anket başka bir oturumda değişti. Güncel sürümü açmadan önce düzenlemelerinizi kopyalayın.");
                    return View("~/Views/SurveyBuilder/Edit.cshtml", model);
                }
                if (model.Status != SurveyStatus.Draft && command is not ("revision" or "close"))
                    return Conflict();
            }
            if (command == "add-step")
            {
                if (model.Steps.Count >= 200) return BadRequest();
                model.Steps.Add(new() { Key = "step" + Guid.NewGuid().ToString("N")[..8], Title = $"Adım {model.Steps.Count + 1}" });
                ModelState.Clear();
            }
            else if (command.StartsWith("remove-step:", StringComparison.Ordinal) ||
                     command.StartsWith("up-step:", StringComparison.Ordinal) ||
                     command.StartsWith("down-step:", StringComparison.Ordinal))
            {
                if (!int.TryParse(command.AsSpan(command.IndexOf(':') + 1), out var index) || index < 0 || index >= model.Steps.Count)
                    return BadRequest();
                if (command.StartsWith("remove-step:", StringComparison.Ordinal)) model.RemoveStep(index);
                else model.MoveStep(index, command.StartsWith("up-step:", StringComparison.Ordinal) ? -1 : 1);
                ModelState.Clear();
            }
            else if (command == "add")
            {
                if (model.Fields.Count >= 200) throw new ArgumentException("En fazla 200 alan olabilir.");
                var key = "question" + Guid.NewGuid().ToString("N")[..8];
                model.Fields.Add(new() { Key = key, Step = Math.Max(0, model.Steps.Count - 1) }); ModelState.Clear();
            }
            else if (command == "template") { model.ApplyTemplate(); ModelState.Clear(); }
            else if (command.StartsWith("remove:") || command.StartsWith("up:") || command.StartsWith("down:"))
            {
                if (!int.TryParse(command.AsSpan(command.IndexOf(':') + 1), out var index) || index < 0 || index >= model.Fields.Count) return BadRequest();
                if (command.StartsWith("remove:", StringComparison.Ordinal)) model.Remove(index);
                else model.Move(index, command.StartsWith("up:", StringComparison.Ordinal) ? -1 : 1);
                ModelState.Clear();
            }
            else if (command is "revision" or "close")
            {
                if (!model.Id.HasValue) return BadRequest();
                if (command == "revision")
                {
                    if (model.Status == SurveyStatus.Draft) return Conflict();
                    await client.StartRevisionAsync(model.Id.Value, model.Revision, cancellationToken);
                }
                else
                {
                    if (model.Published is not { } live) return Conflict();
                    var closed = await client.CloseAsync(model.Id.Value, live.Id, model.Revision, cancellationToken);
                    if (model.Status == SurveyStatus.Draft)
                    {
                        model.Revision = closed.Revision;
                        model.History = closed.Versions;
                        model.Message = $"Sürüm {live.Number} kapatıldı. Taslak düzenlemelerinizi kaydedebilirsiniz.";
                        return View("~/Views/SurveyBuilder/Edit.cshtml", model);
                    }
                }
                return RedirectToAction(nameof(Edit), new { id = model.Id });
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
                    model.Id = saved.Id; model.VersionId = saved.Versions.Last().Id; model.Revision = saved.Revision; model.History = saved.Versions;
                    if (command == "publish") await client.PublishAsync(saved.Id, model.VersionId, saved.Revision, cancellationToken);
                    return RedirectToAction(nameof(Edit), new { id = saved.Id });
                }
            }
            else return BadRequest();
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); }
        catch (SurveyApiException e) when (e.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
        { ModelState.AddModelError("", "Anket yayımlanamadı. Taslak kurallarını ve sorular arasındaki bağlantıları kontrol edin."); }
        catch (SurveySessionException) { Response.StatusCode = 401; ModelState.AddModelError("", "Oturum süresi doldu. Girdiğiniz alanları kopyalayıp yeniden oturum açın."); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { Response.StatusCode = 504; ModelState.AddModelError("", "İstek zaman aşımına uğradı. Tekrar denemeden önce kayıt durumunu kontrol edin."); }
        catch (Exception error) when (error is HttpRequestException or JsonException)
        {
            Response.StatusCode = SurveyRequestErrorsAttribute.StatusFor(error);
            ModelState.AddModelError("", "İşlem tamamlanamadı. Yetkiyi, bağlantıyı ve güncel sürümü kontrol edin. Girdiğiniz alanlar korunuyor.");
        }
        return View("~/Views/SurveyBuilder/Edit.cshtml", model);
    }

    [HttpGet("report/{id:guid}/{versionId:guid}")]
    public async Task<IActionResult> Report(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        var stats = await client.GetStatisticsAsync(id, versionId, cancellationToken);
        var page = await client.GetResponsesAsync(id, versionId, skip, cancellationToken);
        return View("~/Views/SurveyBuilder/Report.cshtml", new SurveyReport(id, versionId, skip, stats, page));
    }

    [HttpGet("report/{id:guid}/{versionId:guid}/csv")]
    public async Task<IActionResult> Csv(Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        return File(await client.GetResponsesCsvAsync(id, versionId, skip, cancellationToken), "text/csv; charset=utf-8", "survey-responses.csv");
    }

    [HttpPost("save")]
    [RequestSizeLimit(307200)]
    public async Task<IActionResult> Save([FromBody] SaveDraft request, CancellationToken cancellationToken)
    {
        if (request is null || request.Schema.ValueKind != JsonValueKind.Object) return BadRequest();
        return await Execute(() => request.Id.HasValue
            ? client.EditAsync(request.Id.Value, request.VersionId, request.Revision, request.Title, request.Schema, cancellationToken)
            : client.CreateAsync(request.Title, request.Schema, cancellationToken));
    }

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
        if (!ModelState.IsValid) return BadRequest();
        try { return Ok(await action()); }
        catch (SurveyApiException exception)
        {
            return Problem(statusCode: (int)exception.StatusCode!.Value, title: "İşlem tamamlanamadı. Yetkiyi, alanları ve güncel sürümü kontrol edin; taslağınız bu ekranda korunuyor.");
        }
    }
}
public sealed record SaveDraft(Guid? Id, Guid VersionId, Guid Revision, string Title, JsonElement Schema);
public sealed record VersionCommand(Guid Id, Guid VersionId, Guid Revision);

public sealed record SurveyListPage(int Skip, IReadOnlyList<SurveyListItem> Items)
{
    public const int Size = 25;
    public bool HasNext => Items.Count > Size && Skip <= int.MaxValue - Size;
}

public sealed record SurveyReport(Guid Id, Guid VersionId, int Skip, SurveyStatistics Statistics, ResponsePage Page);
