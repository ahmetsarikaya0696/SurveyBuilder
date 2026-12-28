using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Survey.Core;
using Survey.Persistence;

internal static class SurveyFileChecks
{
    private static readonly byte[] Pdf = "%PDF-1.7\n%%EOF"u8.ToArray();

    public static async Task RunAsync()
    {
        await using var fixture = await Fixture.Create();
        var manager = fixture.Service;
        var definition = JsonSerializer.SerializeToElement(new
        {
            display = "form", components = new object[]
            {
                new { type = "file", key = "proof", label = "Belge", input = true,
                    validate = new { allowedExtensions = new[] { ".pdf" }, maxSizeBytes = 64 } },
                new { type = "file", key = "other", label = "Diğer", input = true }
            }
        });
        var survey = await manager.CreateAsync("Dosyalar", definition);
        var id = survey.Id;
        var version = survey.Versions.Single().Id;
        await manager.PublishAsync(id, survey.Revision, version);
        var directory = Directory.CreateTempSubdirectory("survey-file-test-");
        try
        {
            var storage = new LocalSurveyFileStorage(directory.FullName);
            var files = new SurveyFilePolicy(storage, new Scanner(true));
            var service = new SurveyService(fixture.Factory, fixture.Scope, filePolicy: files);
            Task<Guid> Upload(string name, byte[]? bytes = null, SurveyFilePolicy? policy = null, SurveyService? svc = null) =>
                (svc ?? new SurveyService(fixture.Factory, fixture.Scope, filePolicy: policy ?? files))
                    .UploadFileAsync(id, version, "user", "proof", name, new MemoryStream(bytes ?? Pdf));
            await Reject<SurveyFileUnavailableException>(() => Upload("disabled.pdf", svc: manager));
            await Reject<ArgumentException>(() => Upload("../unsafe.pdf"));
            await Reject<ArgumentException>(() => Upload("folder\\unsafe.pdf"));
            await Reject<ArgumentException>(() => Upload("unsafe.exe"));
            await Reject<ArgumentException>(() => Upload("image.jpg"));
            await Reject<ArgumentException>(() => Upload("wrong.pdf", "plain"u8.ToArray()));
            await Reject<ArgumentException>(() => Upload("large.pdf", new byte[65]));
            await Reject<SurveyFileUnavailableException>(() => Upload("pending.pdf", policy: new(storage)));
            await Reject<ArgumentException>(() => Upload("infected.pdf", policy: new(storage, new Scanner(false))));
            await Reject<IOException>(() => Upload("failed.pdf", svc: new SurveyService(fixture.WithInterceptor(new FailFinalize()), fixture.Scope, filePolicy: files)));
            Check(!directory.EnumerateFiles().Any(), "Rejected or failed uploads left files on disk.");

            var unscanned = await Upload("bypass.pdf", policy: new(storage, requireScan: false));
            await Reject<SurveyFileUnavailableException>(() => service.DownloadFileAsync(id, version, "user", unscanned));
            await Reject<InvalidSurveyAnswersException>(() => service.SubmitAsync(id, version, "user", JsonSerializer.SerializeToElement(new { proof = unscanned })));
            await service.DeleteFileAsync(id, version, "user", unscanned);

            var first = await Upload("örnek.pdf");
            var second = await Upload("örnek.pdf");
            var third = await Upload("örnek.pdf");
            var retry = await Upload("retry.pdf");
            var offline = new SurveyService(fixture.Factory, fixture.Scope, filePolicy: new(new OfflineStorage()));
            await Reject<SurveyFileUnavailableException>(() => offline.DeleteFileAsync(id, version, "user", retry));
            await Reject<KeyNotFoundException>(() => service.DownloadFileAsync(id, version, "user", retry));
            Check(first != second && directory.EnumerateFiles().All(f => Guid.TryParseExact(f.Name, "N", out _)),
                "Filenames must be unique server keys.");
            var other = new SurveyService(fixture.Factory, new(fixture.Scope.ApplicationId, null, "other", "user")
                { AllowUnassigned = true }, filePolicy: files);
            await Reject<KeyNotFoundException>(() => service.DownloadFileAsync(id, version, "USER", first));
            await Reject<KeyNotFoundException>(() => other.DownloadFileAsync(id, version, "user", first));
            await Reject<KeyNotFoundException>(() => service.DeleteFileAsync(id, version, "guest", first));
            await Reject<KeyNotFoundException>(() => service.DownloadFileAsync(Guid.NewGuid(), version, "user", first));
            await Reject<InvalidSurveyAnswersException>(() => service.SubmitAsync(id, version, "guest", JsonSerializer.SerializeToElement(new { proof = first })));
            await Reject<InvalidSurveyAnswersException>(() => service.SubmitAsync(id, version, "user", JsonSerializer.SerializeToElement(new { other = first })));
            await Reject<InvalidSurveyAnswersException>(() => other.SubmitAsync(id, version, "user", JsonSerializer.SerializeToElement(new { proof = first })));
            await service.DeleteFileAsync(id, version, "user", third);
            await Reject<KeyNotFoundException>(() => service.DownloadFileAsync(id, version, "user", third));

            var step = new SaveSurveyStep(null, 0, 2, JsonSerializer.SerializeToElement(new { proof = first }));
            var saved = await service.SaveStepAsync(id, version, "user", step);
            await Reject<SurveyConflictException>(() => service.DeleteFileAsync(id, version, "user", first));
            var final = JsonSerializer.SerializeToElement(new { proof = second });
            await service.SubmitDraftAsync(id, version, "user", final, saved.Revision);
            await Reject<SurveyConflictException>(() => Upload("closed.pdf"));
            await new SurveyFileCleanup(fixture.Factory, files, new FutureClock()).RunAsync();
            await Reject<KeyNotFoundException>(() => service.DownloadFileAsync(id, version, "user", first));
            var download = await service.DownloadFileAsync(id, version, "user", second);
            Check(download.Content.SequenceEqual(Pdf) && download.Name == "örnek.pdf" && download.ContentType == "application/pdf",
                "Lost original name or content.");
            await Reject<SurveyConflictException>(() => service.DeleteFileAsync(id, version, "user", second));
            var remaining = directory.EnumerateFiles().Single();
            await File.WriteAllBytesAsync(remaining.FullName, new byte[Pdf.Length]);
            await Reject<SurveyFileUnavailableException>(() => service.DownloadFileAsync(id, version, "user", second));
            await using var db = fixture.Factory.CreateDbContext();
            Check(await db.Set<SurveyFileRow>().CountAsync() == 1, "Cleanup did not remove orphan metadata.");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static async Task Reject<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private sealed class FutureClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(2);
    }

    private sealed class Scanner(bool clean) : ISurveyFileScanner
    {
        public Task<bool> IsCleanAsync(Stream content, CancellationToken ct) => Task.FromResult(clean);
    }

    private sealed class OfflineStorage : ISurveyFileStorage
    {
        public Task SaveAsync(Guid key, ReadOnlyMemory<byte> content, CancellationToken ct) => throw new IOException();
        public Task<Stream> OpenReadAsync(Guid key, CancellationToken ct) => throw new IOException();
        public Task DeleteAsync(Guid key, CancellationToken ct) => throw new IOException();
    }

    private sealed class FailFinalize : SaveChangesInterceptor
    {
        private int writes;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ++writes == 2 ? throw new IOException("Simulated DB failure after disk write.") : ValueTask.FromResult(result);
    }
}
