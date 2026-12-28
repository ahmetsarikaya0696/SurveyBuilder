using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

[Authorize(Policy = "SurveyBuilderAdmin")]
[AutoValidateAntiforgeryToken]
[SurveyRequestErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-builder")]
public sealed class SurveyAssignmentsController(ISurveyOperations client) : Controller
{
    private const string Route = "{id:guid}/versions/{versionId:guid}/assignments";
    private ISurveyAssignmentClient Grants => client as ISurveyAssignmentClient ??
        throw new SurveyApiException(System.Net.HttpStatusCode.NotImplemented);

    [HttpGet(Route)]
    public async Task<IActionResult> Index(Guid id, Guid versionId, CancellationToken ct, int skip = 0)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        var version = (await client.GetAsync(id, ct)).Versions.SingleOrDefault(v => v.Id == versionId);
        if (version == null) return NotFound();
        var grants = await Grants.ListAssignmentsAsync(id, versionId, skip, ct);
        return View("~/Views/SurveyBuilder/Assignments.cshtml", new AssignmentPage(id, version, grants, skip));
    }

    [HttpPost(Route)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Assign(Guid id, Guid versionId, [FromForm] string target,
        [FromForm] string recipient, [FromForm] DateOnly? expiry, CancellationToken ct)
    {
        if (!ModelState.IsValid || target is not ("user" or "organization") ||
            string.IsNullOrWhiteSpace(recipient) || recipient.Length > 200 || expiry == DateOnly.MaxValue)
            return BadRequest();
        var end = expiry?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        if (end <= DateTime.UtcNow) return BadRequest();
        await Grants.AssignAsync(id, versionId, target == "user" ? recipient : null,
            target == "organization" ? recipient : null, end, ct);
        return RedirectToAction(nameof(Index), new { id, versionId });
    }

    [HttpPost(Route + "/{assignmentId:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, Guid versionId, Guid assignmentId, CancellationToken ct)
    {
        await Grants.RevokeAsync(id, versionId, assignmentId, ct);
        return RedirectToAction(nameof(Index), new { id, versionId });
    }
}

public sealed record AssignmentPage(Guid SurveyId, SurveyVersion Version, SurveyAssignment[] Grants, int Skip);
