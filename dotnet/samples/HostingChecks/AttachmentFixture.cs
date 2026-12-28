using System.Net;
using SurveyBuilder.Client;
using Survey.Persistence;

internal sealed class AttachmentFixture : ISurveyFileScanner, IDisposable
{
    // TestServer-only scanner. No external application or persistent storage is accessed.
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("survey-hosting-");
    private readonly byte[] sample = "%PDF-1.7\n%%EOF"u8.ToArray();
    public string DirectoryPath => root.FullName;
    public void Dispose() => root.Delete(recursive: true);

    public async Task<bool> IsCleanAsync(Stream content, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        return copy.ToArray().SequenceEqual(sample);
    }

    public async Task<Guid> VerifyAsync(HttpClient http, Guid id, Guid versionId)
    {
        var bff = new SurveyBffClient(http);
        Task<Guid> Upload() => bff.UploadFileAsync(id, versionId, "proof", "İzin belgesi.pdf", new MemoryStream(sample));
        var temporary = await Upload();
        using var rejected = await http.DeleteAsync(bff.GetFilePath(id, versionId, temporary));
        if (rejected.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Unprotected file deletion.");
        await bff.DeleteFileAsync(id, versionId, temporary);
        var fileId = await Upload();
        var file = await bff.DownloadFileAsync(id, versionId, fileId);
        if (file.Name != "İzin belgesi.pdf" || !file.Content.SequenceEqual(sample))
            throw new Exception("BFF lost attachment content.");
        Console.WriteLine("PASS BFF upload, private binary download and CSRF-protected deletion");
        return fileId;
    }
}
