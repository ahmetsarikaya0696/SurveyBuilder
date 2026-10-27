using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

/// <summary>Cookie-authenticated BFF. The host's token provider handles central API delegation.</summary>
[Authorize(Policy = "SurveyBuilderAdmin")]
[AutoValidateAntiforgeryToken]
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
        return View("~/Views/SurveyBuilder/Edit.cshtml", survey);
    }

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
