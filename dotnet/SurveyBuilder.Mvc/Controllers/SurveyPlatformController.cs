using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

/// <summary>Read-only platform console. Central API independently verifies survey.platform permission.</summary>
[Authorize(Policy = "SurveyBuilderPlatform")]
[SurveyRequestErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-platform")]
public sealed class SurveyPlatformController(ISurveyOperations client) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int skip = 0, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        return View("~/Views/SurveyPlatform/Index.cshtml", new PlatformApplications(skip, await client.ListApplicationsAsync(skip, cancellationToken)));
    }

    [HttpGet("{applicationId:guid}")]
    public async Task<IActionResult> Surveys(Guid applicationId, int skip = 0, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        return View("~/Views/SurveyPlatform/Surveys.cshtml", new PlatformSurveys(applicationId, skip, await client.ListApplicationSurveysAsync(applicationId, skip, cancellationToken)));
    }

    [HttpGet("{applicationId:guid}/{id:guid}")]
    public async Task<IActionResult> Versions(Guid applicationId, Guid id, CancellationToken cancellationToken) =>
        View("~/Views/SurveyPlatform/Versions.cshtml", await client.GetApplicationSurveyAsync(applicationId, id, cancellationToken));

    [HttpGet("{applicationId:guid}/{id:guid}/{versionId:guid}")]
    public async Task<IActionResult> Report(Guid applicationId, Guid id, Guid versionId, int skip = 0, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || skip < 0) return BadRequest();
        return View("~/Views/SurveyPlatform/Report.cshtml", new PlatformReport(applicationId, id, versionId, skip,
            await client.GetApplicationStatisticsAsync(applicationId, id, versionId, cancellationToken),
            await client.GetApplicationResponsesAsync(applicationId, id, versionId, skip, cancellationToken)));
    }
}
public sealed record PlatformApplications(int Skip, IReadOnlyList<SurveyApplication> Items);
public sealed record PlatformSurveys(Guid ApplicationId, int Skip, IReadOnlyList<SurveyListItem> Items);
public sealed record PlatformReport(Guid ApplicationId, Guid Id, Guid VersionId, int Skip, SurveyStatistics Statistics, ResponsePage Page);
