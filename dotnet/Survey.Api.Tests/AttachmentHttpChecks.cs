using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using SurveyBuilder.Client;

internal static class AttachmentHttpChecks
{
    public static async Task RunAsync(SurveyClient client, TestToken token, HttpClient http)
    {
        token.Value = "X.manage";
        var survey = await client.CreateAsync("Belge", JsonSerializer.SerializeToElement(new
        {
            display = "form", components = new[] { new { type = "file", key = "proof", label = "Dosya", input = true } }
        }));
        var id = survey.Id;
        var version = survey.Versions.Single().Id;
        await client.PublishAsync(id, version, survey.Revision);
        var bytes = new byte[ISurveyFileClient.MaxBytes];
        "%PDF-1.7\n"u8.CopyTo(bytes);
        "%%EOF"u8.CopyTo(bytes.AsSpan(bytes.Length - 5));
        Task<Guid> Upload(string name) => client.UploadFileAsync(id, version, "proof", name, new MemoryStream(bytes));

        await Reject(HttpStatusCode.Forbidden, () => Upload("1.pdf"));
        token.Value = "X.respond";
        await Reject(HttpStatusCode.BadRequest, () => Upload("../1.pdf"));
        await Reject(HttpStatusCode.BadRequest, () => Upload("1.jpg"));
        using var oversized = new HttpRequestMessage(HttpMethod.Post, $"/api/surveys/{id}/versions/{version}/files/proof")
        {
            Content = new ByteArrayContent(new byte[ISurveyFileClient.MaxBytes + 1])
        };
        oversized.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        oversized.Headers.Add("X-Survey-File-Name", "too-big.pdf");
        oversized.Headers.Authorization = new("Bearer", token.Value);
        using var rejected = await http.SendAsync(oversized);
        if (rejected.StatusCode != HttpStatusCode.RequestEntityTooLarge) throw new Exception("Missing upload limit.");

        const string name = "Çağrı 100%.pdf";
        var file = await Upload(name);
        var download = await client.DownloadFileAsync(id, version, file);
        if (download.Name != name || download.ContentType != "application/pdf" || !download.Content.SequenceEqual(bytes))
            throw new Exception("Attachment content or name changed in transport.");
        token.Value = "Y.respond";
        await Reject(HttpStatusCode.NotFound, () => client.DownloadFileAsync(id, version, file));
        await Reject(HttpStatusCode.NotFound, () => client.DeleteFileAsync(id, version, file));
        token.Value = "X.respond";
        await client.DeleteFileAsync(id, version, file);
        await Reject(HttpStatusCode.NotFound, () => client.DownloadFileAsync(id, version, file));
        await Reject(HttpStatusCode.UnprocessableEntity, () => client.SubmitAsync(id, version, JsonSerializer.SerializeToElement(new { proof = file })));

        token.Value = "X.manage";
        var grant = await client.AssignAsync(id, version, "123", null, null);
        token.Value = "X.respond";
        var active = await client.UploadFileAsync(id, version, "proof", "active.pdf", new MemoryStream("%PDF-1.7\n%%EOF"u8.ToArray()));
        var answers = JsonSerializer.SerializeToElement(new { proof = active });
        await client.SubmitAsync(id, version, answers);
        token.Value = "X.manage";
        await client.RevokeAsync(id, version, grant.Id);
        token.Value = "X.respond";
        await Reject(HttpStatusCode.NotFound, () => client.DownloadFileAsync(id, version, active));
    }

    private static async Task Reject(HttpStatusCode expected, Func<Task> action)
    {
        try { await action(); }
        catch (SurveyApiException error) when (error.StatusCode == expected) { return; }
        throw new Exception($"Expected HTTP {expected}.");
    }
}
