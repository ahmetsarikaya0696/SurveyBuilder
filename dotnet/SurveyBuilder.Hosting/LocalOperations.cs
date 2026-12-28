using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Survey.Api;
using SurveyBuilder.Client;
using P = Survey.Persistence;
using C = Survey.Core;

namespace SurveyBuilder.Hosting;

internal sealed partial class LocalOperations(IDbContextFactory<P.SurveyDbContext> factory, C.IRuleRunner runner,
    ISurveyUserContext user, AccessGate gate, IServiceProvider services, IConfiguration configuration) : ISurveyOperations, ISurveyDraftClient
{
    private P.SurveyService Service(Guid app) =>
        new(factory, user.Scope(configuration, app), ruleRunner: runner, filePolicy: services.GetService<P.SurveyFilePolicy>())
        {
            ResolveRuleExtensions = () => services.GetServices<C.ISurveyRuleExtension>()
        };
    private P.SurveyReporting Reports(Guid app) => new(factory, user.Scope(configuration, app));

    private async Task<T> Run<T>(string policy, Func<Task<T>> action, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await gate.CheckAsync(policy);
        try { return await action(); }
        catch (C.InvalidSurveyAnswersException e) { throw new SurveyAnswerException(e.Issues.Select(i => new AnswerIssue(i.Field, i.Message)).ToArray()); }
        catch (C.RuleCompilationException) { throw new SurveyApiException(HttpStatusCode.UnprocessableEntity); }
        catch (C.RuleRunnerUnavailableException) { throw new SurveyApiException(HttpStatusCode.ServiceUnavailable); }
        catch (KeyNotFoundException) { throw new SurveyApiException(HttpStatusCode.NotFound); }
        catch (P.SurveyFileUnavailableException) { throw new SurveyApiException(HttpStatusCode.ServiceUnavailable); }
        catch (C.SurveyStepIncompleteException) { throw new SurveyAnswerException([new("$", "STEP_INCOMPLETE")]); }
        catch (ArgumentException) { throw new SurveyApiException(HttpStatusCode.BadRequest); }
        catch (C.SurveyConflictException) { throw new SurveyApiException(HttpStatusCode.Conflict); }
        catch (DbUpdateConcurrencyException) { throw new SurveyApiException(HttpStatusCode.Conflict); }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException {Number:2601 or 2627})
        { throw new SurveyApiException(HttpStatusCode.Conflict); }
    }

    private static SurveyVersion Version(C.SurveyVersionSnapshot v) =>
        new(v.Id, v.Number, v.Title, v.Schema, (SurveyStatus)v.Status, v.PublishedAt);
    private static SurveyDetails Details(P.StoredSurvey s) =>
        new(s.Id, s.ApplicationId, s.Revision, s.Versions.Select(Version).ToArray());
    private static SurveyStatistics Stats(P.SurveyStatistics s) =>
        new(s.VersionId, s.Responses, s.Questions.Select(q => new QuestionStatistics(q.Key, q.Label, q.Answered, q.Choices)).ToArray());
    private static ResponsePage Page(P.ResponsePage p) =>
        new(p.Total, p.Items.Select(i => new SurveyResponse(i.Id, i.SubjectId, i.SubmittedAt, i.Answers)).ToArray());
    private static IReadOnlyList<SurveyListItem> Items(IReadOnlyList<P.SurveySummary> items) =>
        items.Select(s => new SurveyListItem(s.Id, s.Title)).ToArray();
    private async Task<RuleFeedback> Review(Guid id, Guid version, RuleEdit edit, bool save, CancellationToken ct)
    {
        var result = await Service(user.ApplicationId).ReviewRulesAsync(id, version, new(edit.Revision, edit.Source, edit.Sample), save, ct);
        return new(result.Diagnostics.Select(d => new RuleDiagnostic(d.Code, d.Message, d.Line, d.Column, d.IsError)).ToArray(),
            result.Issues.Select(i => new AnswerIssue(i.Field, i.Message)).ToArray(), result.SavedRevision);
    }

    public Task<IReadOnlyList<SurveyListItem>> ListAsync(int skip = 0, int take = 25, CancellationToken ct = default) =>
        Run<IReadOnlyList<SurveyListItem>>("SurveyManager", async () => Items(await Service(user.ApplicationId).ListAsync(skip, take, ct)), ct);

    public Task<SurveyDetails> CreateAsync(string title, JsonElement schema, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyManager", async () => Details(await Service(user.ApplicationId).CreateAsync(title, schema, ct)), ct);

    public Task<SurveyDetails> GetAsync(Guid id, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyManager", async () => Details(await Service(user.ApplicationId).GetAsync(id, ct)), ct);

    public Task<SurveyDetails> EditAsync(Guid id, Guid versionId, Guid revision, string title, JsonElement schema, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyManager", async () => Details(await Service(user.ApplicationId).EditDraftAsync(id, revision, versionId, title, schema, ct)), ct);

    public Task<SurveyDetails> StartRevisionAsync(Guid id, Guid revision, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyManager", async () => Details(await Service(user.ApplicationId).StartRevisionAsync(id, revision, ct)), ct);

    public Task<SurveyDetails> PublishAsync(Guid id, Guid versionId, Guid revision, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyManager", async () => Details(await Service(user.ApplicationId).PublishAsync(id, revision, versionId, ct)), ct);

    public Task<SurveyDetails> CloseAsync(Guid id, Guid versionId, Guid revision, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyManager", async () => Details(await Service(user.ApplicationId).CloseAsync(id, revision, versionId, ct)), ct);

    public Task<SurveyVersion> GetPublishedAsync(Guid id, CancellationToken ct = default) =>
        Run<SurveyVersion>("SurveyRespondent", async () => Version(await Service(user.ApplicationId).GetPublishedAsync(id, ct)), ct);

    public Task<SurveyReceipt> SubmitAsync(Guid id, Guid versionId, JsonElement answers, CancellationToken ct = default) =>
        Run<SurveyReceipt>("SurveyRespondent", async () => {
            var receipt = await Service(user.ApplicationId).SubmitAsync(id, versionId, user.UserId!, answers, ct);
            return new SurveyReceipt(receipt.Id, receipt.VersionId, receipt.SubmittedAt);
        }, ct);

    private static SurveyProgress Progress(C.SurveyProgress p) => new(p.VersionId, p.Revision, p.NextKey, p.Answers, p.ReceiptId);

    public Task<SurveyProgress> GetProgressAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () => Progress(await Service(user.ApplicationId).GetProgressAsync(id, versionId, user.UserId!, ct)), ct);

    public Task<SurveyProgress> SaveStepAsync(Guid id, Guid versionId, SaveSurveyStep step, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () => Progress(await Service(user.ApplicationId).SaveStepAsync(id, versionId, user.UserId!,
            new(step.Revision, step.Step, step.PageSize, step.Answers), ct)), ct);

    public Task<SurveyReceipt> SubmitDraftAsync(Guid id, Guid versionId, JsonElement answers, Guid? revision, CancellationToken ct = default) =>
        Run("SurveyRespondent", async () => {
            var receipt = await Service(user.ApplicationId).SubmitDraftAsync(id, versionId, user.UserId!, answers, revision, ct);
            return new SurveyReceipt(receipt.Id, receipt.VersionId, receipt.SubmittedAt);
        }, ct);

    public Task<SurveyStatistics> GetStatisticsAsync(Guid id, Guid versionId, CancellationToken ct = default) =>
        Run<SurveyStatistics>("SurveyManager", async () => Stats(await Reports(user.ApplicationId).GetStatisticsAsync(id, versionId, ct)), ct);

    public Task<ResponsePage> GetResponsesAsync(Guid id, Guid versionId, int skip = 0, CancellationToken ct = default) =>
        Run<ResponsePage>("SurveyManager", async () => Page(await Reports(user.ApplicationId).GetResponsesAsync(id, versionId, skip, 10, ct)), ct);

    public Task<byte[]> GetResponsesCsvAsync(Guid id, Guid versionId, int skip = 0, CancellationToken ct = default) =>
        Run<byte[]>("SurveyManager", async () => Encoding.UTF8.GetBytes(P.SurveyReporting.ToCsv(await Reports(user.ApplicationId).GetResponsesAsync(id, versionId, skip, 10, ct))), ct);

    public Task<IReadOnlyList<SurveyApplication>> ListApplicationsAsync(int skip = 0, CancellationToken ct = default) =>
        Run<IReadOnlyList<SurveyApplication>>("SurveyPlatformAdmin", async () => (await new P.ApplicationRegistry(factory).ListAsync(skip, 25, ct)).Select(a => new SurveyApplication(a.Id, a.Code, a.Name, a.IsEnabled)).ToArray(), ct);

    public Task<IReadOnlyList<SurveyListItem>> ListApplicationSurveysAsync(Guid applicationId, int skip = 0, CancellationToken ct = default) =>
        Run<IReadOnlyList<SurveyListItem>>("SurveyPlatformAdmin", async () => Items(await Service(applicationId).ListAsync(skip, 25, ct)), ct);

    public Task<SurveyDetails> GetApplicationSurveyAsync(Guid applicationId, Guid id, CancellationToken ct = default) =>
        Run<SurveyDetails>("SurveyPlatformAdmin", async () => Details(await Service(applicationId).GetAsync(id, ct)), ct);

    public Task<SurveyStatistics> GetApplicationStatisticsAsync(Guid applicationId, Guid id, Guid versionId, CancellationToken ct = default) =>
        Run<SurveyStatistics>("SurveyPlatformAdmin", async () => Stats(await Reports(applicationId).GetStatisticsAsync(id, versionId, ct)), ct);

    public Task<ResponsePage> GetApplicationResponsesAsync(Guid applicationId, Guid id, Guid versionId, int skip = 0, CancellationToken ct = default) =>
        Run<ResponsePage>("SurveyPlatformAdmin", async () => Page(await Reports(applicationId).GetResponsesAsync(id, versionId, skip, 10, ct)), ct);

    public Task<RuleSurvey[]> ListRuleSurveysAsync(int skip, CancellationToken ct = default) =>
        Run<RuleSurvey[]>("SurveyRuleDeveloper", async () => (await Service(user.ApplicationId).ListAsync(skip, 25, ct)).Select(x => new RuleSurvey(x.Id, x.Title)).ToArray(), ct);

    public Task<RuleVersion[]> ListRuleVersionsAsync(Guid id, CancellationToken ct = default) =>
        Run<RuleVersion[]>("SurveyRuleDeveloper", async () => (await Service(user.ApplicationId).GetAsync(id, ct)).Versions.Select(v => new RuleVersion(v.Id, v.Number, v.Title, v.Status == C.SurveyVersionStatus.Draft)).ToArray(), ct);

    public Task<RuleDocument> GetRulesAsync(Guid id, Guid version, CancellationToken ct = default) =>
        Run<RuleDocument>("SurveyRuleDeveloper", async () => {
            var doc = await Service(user.ApplicationId).GetRulesAsync(id, version, ct);
            return new RuleDocument(doc.Revision, doc.Version, doc.Title, doc.Editable, doc.Source,
                doc.Fields.Select(f => new RuleField(f.Path, f.Type, f.Label, f.Choices)
                { Condition = f.Condition is { } c ? new RuleCondition(c.Path, c.Value) : null }).ToArray());
        }, ct);

    public Task<RuleFeedback> CheckRulesAsync(Guid id, Guid version, RuleEdit edit, CancellationToken ct = default) =>
        Run<RuleFeedback>("SurveyRuleDeveloper", async () => await Review(id, version, edit, false, ct), ct);

    public Task<RuleFeedback> SaveRulesAsync(Guid id, Guid version, RuleEdit edit, CancellationToken ct = default) =>
        Run<RuleFeedback>("SurveyRuleDeveloper", async () => await Review(id, version, edit, true, ct), ct);
}
