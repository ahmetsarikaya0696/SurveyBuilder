using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

/// <summary>Same-origin cookie BFF for WebAssembly. Central bearer tokens remain in the host.</summary>
[Authorize]
[AutoValidateAntiforgeryToken]
[SurveyRequestErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-response")]
public sealed class SurveyResponseController(ISurveyOperations client, IAntiforgery antiforgery) : ControllerBase
{
    [HttpGet("csrf")]
    public IActionResult Csrf() => Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Execute(async () => await client.GetPublishedAsync(id, cancellationToken));

    [HttpGet("{id:guid}/versions/{versionId:guid}/progress")]
    public Task<IActionResult> Progress(Guid id, Guid versionId, CancellationToken ct) =>
        Execute(async () => await Drafts.GetProgressAsync(id, versionId, ct));

    [HttpPut("{id:guid}/versions/{versionId:guid}/progress")]
    [RequestSizeLimit(307200)]
    public async Task<IActionResult> SaveStep(Guid id, Guid versionId, [FromBody] SaveSurveyStep step, CancellationToken ct)
    {
        if (!ModelState.IsValid || step is null || step.Answers.ValueKind != JsonValueKind.Object) return BadRequest();
        return await Execute(async () => await Drafts.SaveStepAsync(id, versionId, step, ct));
    }

    private ISurveyDraftClient Drafts => client as ISurveyDraftClient
        ?? throw new SurveyApiException(System.Net.HttpStatusCode.NotImplemented);

    [HttpPost("{id:guid}/versions/{versionId:guid}")]
    [RequestSizeLimit(307200)]
    public async Task<IActionResult> Submit(Guid id, Guid versionId, [FromBody] AnswerRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || request is null || request.Answers.ValueKind != JsonValueKind.Object) return BadRequest();
        if (request.Revision != null)
            return await Execute(async () => await Drafts.SubmitDraftAsync(id, versionId, request.Answers, request.Revision, cancellationToken));
        return await Execute(async () => await client.SubmitAsync(id, versionId, request.Answers, cancellationToken));
    }

    private async Task<IActionResult> Execute(Func<Task<object>> action)
    {
        try { return Ok(await action()); }
        catch (SurveyAnswerException error) { return UnprocessableEntity(new { error.Issues }); }
        catch (SurveyApiException error) { return StatusCode((int)error.StatusCode!.Value); }
    }
}
public sealed record AnswerRequest(JsonElement Answers, Guid? Revision = null);
