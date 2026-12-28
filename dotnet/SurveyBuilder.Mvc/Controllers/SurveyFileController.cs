using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Controllers;

/// <summary>Cookie BFF with the same-origin respondent prefix and antiforgery protection for all mutations.</summary>
[Authorize]
[AutoValidateAntiforgeryToken]
[SurveyRequestErrors]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("survey-response")]
public sealed class SurveyFileController(ISurveyOperations client) : ControllerBase
{
    private const string Path = "{id:guid}/versions/{versionId:guid}/files";
    private ISurveyFileClient Files => client as ISurveyFileClient
        ?? throw new SurveyApiException(System.Net.HttpStatusCode.NotImplemented);

    [HttpPost(Path + "/{questionKey}")]
    [RequestSizeLimit(ISurveyFileClient.MaxBytes)]
    public async Task<IActionResult> Upload(Guid id, Guid versionId, string questionKey, CancellationToken ct)
    {
        if (Request.ContentType != "application/octet-stream" ||
            !Request.Headers.TryGetValue("X-Survey-File-Name", out var name) ||
            name.Count != 1 || name[0] is not { Length: > 0 and <= 2400 } encoded)
            return BadRequest();
        var fileId = await Files.UploadFileAsync(id, versionId, questionKey, Uri.UnescapeDataString(encoded), Request.Body, ct);
        return Content(fileId.ToString("D"));
    }

    [HttpGet(Path + "/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid versionId, Guid fileId, CancellationToken ct)
    {
        var file = await Files.DownloadFileAsync(id, versionId, fileId, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file.Content, file.ContentType, file.Name);
    }

    [HttpDelete(Path + "/{fileId:guid}")]
    public async Task<IActionResult> Delete(Guid id, Guid versionId, Guid fileId, CancellationToken ct)
    {
        await Files.DeleteFileAsync(id, versionId, fileId, ct);
        return NoContent();
    }
}
