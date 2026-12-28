using SurveyBuilder.Client;

namespace SurveyBuilder.Hosting;

internal sealed partial class LocalOperations : ISurveyFileClient
{
    public Task<Guid> UploadFileAsync(Guid id, Guid versionId, string questionKey, string fileName,
        Stream content, CancellationToken ct = default) =>
        Run("SurveyRespondent", () => Service(user.ApplicationId).UploadFileAsync(id, versionId, user.UserId!,
            questionKey, fileName, content, ct), ct);

    public Task<SurveyDownload> DownloadFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () =>
        {
            var file = await Service(user.ApplicationId).DownloadFileAsync(id, versionId, user.UserId!, fileId, ct);
            return new SurveyDownload(file.Name, file.ContentType, file.Content);
        }, ct);

    public Task DeleteFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () =>
        {
            await Service(user.ApplicationId).DeleteFileAsync(id, versionId, user.UserId!, fileId, ct);
            return true;
        }, ct);
}
