using System.Net;
using System.Net.Http.Headers;

namespace SurveyBuilder.Client;

/// <summary>Private attachment content returned only after respondent checks.</summary>
public sealed record SurveyDownload(string Name, string ContentType, byte[] Content);

/// <summary>Optional attachment capability of the respondent transport.</summary>
public interface ISurveyFileClient
{
    /// <summary>Absolute ceiling. Published questions can impose a smaller limit.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;
    /// <summary>Send bytes for one published file field. Use the returned GUID as its answer.</summary>
    Task<Guid> UploadFileAsync(Guid id, Guid versionId, string questionKey, string fileName,
        Stream content, CancellationToken ct = default);
    /// <summary>Retrieve a file owned by this respondent and version.</summary>
    Task<SurveyDownload> DownloadFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default);
    /// <summary>Remove an unused upload. Referenced files must first be removed in a revisioned answer save.</summary>
    Task DeleteFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default);
}

public sealed partial class SurveyClient : ISurveyFileClient
{
    private FileTransport Attachments => new(httpClient, "api/surveys", AuthenticateAsync);

    /// <inheritdoc />
    public Task<Guid> UploadFileAsync(Guid id, Guid versionId, string questionKey, string fileName,
        Stream content, CancellationToken ct = default) =>
        Attachments.UploadAsync(id, versionId, questionKey, fileName, content, ct);

    /// <inheritdoc />
    public Task<SurveyDownload> DownloadFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default) =>
        Attachments.DownloadAsync(id, versionId, fileId, ct);

    /// <inheritdoc />
    public Task DeleteFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default) =>
        Attachments.DeleteAsync(id, versionId, fileId, ct);
}

public sealed partial class SurveyBffClient : ISurveyFileClient
{
    private FileTransport Attachments => new(http, prefix, async (request, ct) =>
    {
        if (request.Method == HttpMethod.Get) return;
        var token = await Send(new(HttpMethod.Get, $"{prefix}/csrf"), SurveyJsonContext.Default.BffAntiforgeryToken, ct);
        if (string.IsNullOrWhiteSpace(token.Token)) throw new InvalidOperationException("Host antiforgery token is missing.");
        request.Headers.Add("RequestVerificationToken", token.Token);
    });

    /// <summary>Same-origin relative URL for the authenticated browser download.</summary>
    public string GetFilePath(Guid id, Guid versionId, Guid fileId) => Attachments.FilePath(id, versionId, fileId);

    /// <inheritdoc />
    public Task<Guid> UploadFileAsync(Guid id, Guid versionId, string questionKey, string fileName,
        Stream content, CancellationToken ct = default) =>
        Attachments.UploadAsync(id, versionId, questionKey, fileName, content, ct);

    /// <inheritdoc />
    public Task<SurveyDownload> DownloadFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default) =>
        Attachments.DownloadAsync(id, versionId, fileId, ct);

    /// <inheritdoc />
    public Task DeleteFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct = default) =>
        Attachments.DeleteAsync(id, versionId, fileId, ct);
}

// Separate binary transport. JSON responses retain their existing, smaller buffer limit.
internal sealed class FileTransport(HttpClient client, string prefix,
    Func<HttpRequestMessage, CancellationToken, Task> authenticate)
{
    private string Path(Guid id, Guid versionId) => $"{prefix}/{id}/versions/{versionId}/files/";
    internal string FilePath(Guid id, Guid versionId, Guid fileId) => Path(id, versionId) + fileId;

    internal async Task<Guid> UploadAsync(Guid id, Guid versionId, string key, string name, Stream content, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) ||
            string.IsNullOrWhiteSpace(name) || name.Length > 200) throw new SurveyApiException(HttpStatusCode.BadRequest);
        using var request = new HttpRequestMessage(HttpMethod.Post, Path(id, versionId) + key);
        request.Headers.Add("X-Survey-File-Name", Uri.EscapeDataString(name));
        request.Content = new ByteArrayContent(await BoundedAsync(content, ct));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        await authenticate(request, ct);
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) await AnswerProblem.ThrowAsync(response, ct);
        if (!Guid.TryParseExact(await response.Content.ReadAsStringAsync(ct), "D", out var value) || value == Guid.Empty)
            throw new SurveyApiException(HttpStatusCode.BadGateway);
        return value;
    }

    internal async Task<SurveyDownload> DownloadAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, FilePath(id, versionId, fileId));
        await authenticate(request, ct);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw new SurveyApiException(response.StatusCode);
        var headers = response.Content.Headers;
        var name = headers.ContentDisposition?.FileNameStar ?? headers.ContentDisposition?.FileName?.Trim('"');
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || name.Any(c => char.IsControl(c) || c is '/' or '\\' or ':') ||
            headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "application/pdf"))
            throw new SurveyApiException(HttpStatusCode.BadGateway);
        await using var content = await response.Content.ReadAsStreamAsync(ct);
        return new(name, headers.ContentType.MediaType, await BoundedAsync(content, ct));
    }

    internal async Task DeleteAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, FilePath(id, versionId, fileId));
        await authenticate(request, ct);
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) await AnswerProblem.ThrowAsync(response, ct);
    }

    private static async Task<byte[]> BoundedAsync(Stream content, CancellationToken ct)
    {
        var buffer = new byte[81920];
        using var output = new MemoryStream();
        int size;
        while ((size = await content.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + size > ISurveyFileClient.MaxBytes)
                throw new SurveyApiException(HttpStatusCode.RequestEntityTooLarge);
            output.Write(buffer, 0, size);
        }
        return output.ToArray();
    }
}
