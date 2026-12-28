using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Blazor;
using SurveyBuilder.Client;

internal static class RunnerChecks
{
    public static void Run()
    {
        using var context = new TestContext();
        context.Services.AddSurveyBuilderBlazor(ui => ui.Classes.PrimaryButton = "host-primary");
        var service = new NamedSteps();
        context.Services.AddSingleton<ISurveyRespondentClient>(service);
        context.Services.AddSingleton<ISurveyResponseReader>(service);
        var id = Guid.NewGuid();
        var cancelled = false;
        var visible = true;
        var completed = 0;
        var dialog = context.RenderComponent<SurveyDialog>(p => p.Add(d => d.SurveyId, id)
            .Add(d => d.VisibleChanged, value => visible = value).Add(d => d.OnCancelled, () => cancelled = true));
        dialog.Find("dialog").KeyDown("Escape");
        Check(cancelled && !visible && dialog.FindAll("dialog").Count == 0, "Dialog did not close.");
        dialog.Dispose();

        var runner = context.RenderComponent<SurveyRunner>(p => p.Add(d => d.SurveyId, id)
            .Add(d => d.OnCompleted, receipt => completed++));
        void Click(string label) => runner.FindAll("button").Single(b => b.TextContent == label).Click();
        Check(runner.Find("button.host-primary").TextContent == "İleri", "Theme configuration missing.");
        Check(runner.Find("h3").TextContent == "Kapsam", "Missing first title.");
        runner.Find("input[value=yes]").Change("yes");
        runner.Find("input[type=number]").Change("1.1");
        Click("İleri");
        Check(service.Saves == 0, "Minimum was ignored.");
        runner.Find("input[type=number]").Change("4.1");
        Click("İleri");
        runner.WaitForAssertion(() => Check(service.Saves == 1 && runner.Find("h3").TextContent == "Belge", "Step not advanced."));
        Check(runner.Find("input[type=date]").GetAttribute("aria-required") == "true", "Conditional required missing.");
        Click("Önizle");
        Check(service.Saves == 1 && runner.FindAll("dl").Count == 0, "Required fields ignored.");
        runner.Find("input[type=date]").Change("2026-12-24");
        var input = runner.FindComponent<InputFile>();
        input.UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "bad.jpg"));
        Check(service.Uploads == 0, "Disallowed file reached the server.");
        runner.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "valid.pdf"));
        runner.WaitForAssertion(() => Check(service.Uploads == 1 && runner.Markup.Contains("Belge eklendi", StringComparison.OrdinalIgnoreCase), "Upload missing."));
        Click("Belgeyi yanıttan kaldır");
        Check(service.Deletes == 1, "Unused upload was not removed.");
        runner.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "valid.pdf"));
        Click("Önizle");
        runner.WaitForAssertion(() => Check(runner.FindAll("dl").Count == 2 && service.Saves == 2, "Final snapshot not saved before preview."));
        Check(runner.FindAll("input").Count == 0 && runner.Markup.Contains("Evet"), "Preview not read-only or using raw value.");
        Click("Düzenle");
        Check(runner.Find("input[type=date]").GetAttribute("value") == "2026-12-24", "Date lost on edit.");
        Click("Önizle");
        Click("Gönder");
        runner.WaitForAssertion(() => Check(completed == 1 && service.Submitted, "Completion missing."));
        runner.Dispose();

        var restored = context.RenderComponent<SurveyRunner>(p => p.Add(d => d.SurveyId, id));
        restored.WaitForAssertion(() => Check(restored.FindAll("dl").Count == 2 && restored.Markup.Contains("Evet"), "Own response unavailable."));
        Check(restored.FindAll("input,button,textarea").Count == 0, "Read-only response rendered mutation controls.");
        Console.WriteLine("PASS named steps, rules, attachment, preview, submit, own response and Escape dismissal");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private sealed class NamedSteps : ISurveyDraftClient, ISurveyFileClient, ISurveyResponseReader
    {
        private readonly Guid version = Guid.NewGuid();
        private readonly Guid file = Guid.NewGuid();
        private readonly JsonElement schema = JsonDocument.Parse("""
            {"display":"form","steps":[
                {"key":"first","title":"Kapsam","fields":["eligible","amount"]},
                {"key":"second","title":"Belge","fields":["date","upload"]}],
             "components":[
                {"key":"eligible","type":"radio","input":true,"label":"Seçim","values":[{"value":"yes","label":"Evet"},{"value":"no","label":"Hayır"}]},
                {"key":"amount","type":"number","input":true,"label":"Miktar","validate":{"min":"2"}},
                {"key":"date","type":"date","input":true,"label":"Tarih","validate":{"requiredIf":{"when":"eligible","eq":"yes"}}},
                {"key":"upload","type":"file","input":true,"label":"Dosya","validate":{"required":true,"allowedExtensions":[".pdf"]}}]}
            """).RootElement.Clone();
        private SurveyProgress? progress;
        private readonly Guid receipt = Guid.NewGuid();
        public int Saves { get; private set; }
        public int Uploads { get; private set; }
        public int Deletes { get; private set; }
        public bool Submitted { get; private set; }
        public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(new SurveyVersion(version, 1, "Anket", schema, SurveyStatus.Published, DateTimeOffset.UtcNow));
        public Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, CancellationToken ct) =>
            Task.FromResult(Submitted
                ? new SurveyProgress(version, null, null, JsonSerializer.SerializeToElement(new {}), receipt)
                : progress ?? new SurveyProgress(version, null, null, JsonSerializer.SerializeToElement(new {}), null));
        public Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, SaveSurveyStep step, CancellationToken ct)
        {
            Check(step.Revision == progress?.Revision, "Stale revision.");
            var cursor = SurveyContract.ValidateStep(schema, step, progress?.NextKey, progress?.Answers);
            Saves++;
            progress = new(version, Guid.NewGuid(), cursor, step.Answers, null);
            return Task.FromResult(progress);
        }
        public Task<SurveyReceipt> SubmitDraftAsync(Guid id, Guid versionId, JsonElement answers, Guid? revision, CancellationToken ct)
        {
            Check(revision == progress?.Revision && answers.GetProperty("upload").GetGuid() == file, "Wrong attachment or revision.");
            SurveyContract.ValidateSubmission(schema, answers, progress?.NextKey, progress?.Answers);
            Submitted = true;
            return Task.FromResult(new SurveyReceipt(receipt, version, DateTimeOffset.UtcNow));
        }
        public Task<SurveyResponse> GetMyResponseAsync(Guid id, Guid versionId, CancellationToken ct) =>
            Task.FromResult(new SurveyResponse(receipt, "me", DateTimeOffset.UtcNow, progress!.Answers) { Schema = schema, Title = "Anket" });
        public Task<Guid> UploadFileAsync(Guid id, Guid versionId, string questionKey, string fileName, Stream content, CancellationToken ct)
        {
            Check(questionKey == "upload" && fileName == "valid.pdf", "File metadata invalid.");
            Uploads++;
            return Task.FromResult(file);
        }
        public Task<SurveyDownload> DownloadFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteFileAsync(Guid id, Guid versionId, Guid fileId, CancellationToken ct)
        {
            Check(fileId == file, "Unexpected deletion.");
            Deletes++;
            return Task.CompletedTask;
        }
        public Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken ct) => throw new NotSupportedException();
    }
}
