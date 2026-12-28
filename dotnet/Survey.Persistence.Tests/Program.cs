using System.Data.Common;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Survey.Core;
using Survey.Persistence;

var count = 0;
await Run("expired grants can be renewed atomically without reopening unassigned access", async () =>
{
    await using var fixture = await Fixture.Create();
    var app = fixture.Scope.ApplicationId;
    var time = new TestClock();
    var manager = new SurveyService(fixture.Factory, new(app, null, null, "admin"), time);
    var user = new SurveyService(fixture.Factory, new(app, null, null, "reader"), time);
    var legacy = new SurveyService(fixture.Factory, new(app, null, null, "reader") { AllowUnassigned = true }, time);
    var survey = await manager.CreateAsync("Renewal", Schema());
    var id = survey.Id;
    var v = survey.Versions[0].Id;
    await manager.PublishAsync(id, survey.Revision, v);
    Equal(0, (await user.GetAvailableSurveysAsync()).Count);
    Equal(1, (await legacy.GetAvailableSurveysAsync()).Count);
    var first = await manager.AssignAsync(id, v, "reader", null, time.GetUtcNow().AddHours(1));
    Equal(v, (await user.GetPublishedAsync(id)).Id);
    await Throws<SurveyConflictException>(() => manager.AssignAsync(id, v, "reader", null, null));
    time.Now = time.Now.AddHours(1);
    await Throws<KeyNotFoundException>(() => legacy.GetPublishedAsync(id));
    var second = await manager.AssignAsync(id, v, "reader", null, null);
    Equal(false, first.Id == second.Id);
    Equal(second.Id, (await manager.ListAssignmentsAsync(id, v)).Single().Id);
    Equal(v, (await user.GetPublishedAsync(id)).Id);
    await manager.RevokeAsync(id, v, second.Id);
    await Throws<KeyNotFoundException>(() => legacy.GetPublishedAsync(id));
});
await Run("attachment lifecycle and isolation", SurveyFileChecks.RunAsync);
await Run("respondent progress, revision conflicts, ownership and atomic completion", async () =>
{
    await using var fixture = await Fixture.Create();
    var svc = fixture.Service;
    var survey = await svc.CreateAsync("Steps", Schema());
    var id = survey.Id;
    var v = survey.Versions[0].Id;
    await svc.PublishAsync(id, survey.Revision, v);
    var partial = JsonSerializer.SerializeToElement(new { service = new { selection = "yes", comment = "Good" } });
    var first = new SaveSurveyStep(null, 0, 1, partial);
    await Throws<ArgumentException>(() => svc.SaveStepAsync(id, v, "a", first with { Step = 1 }));
    await Throws<ArgumentException>(() => svc.SaveStepAsync(id, v, "a", first with { Answers = JsonSerializer.SerializeToElement(new { }) }));
    var saved = await svc.SaveStepAsync(id, v, "a", first);
    Equal("features", saved.NextKey!);
    Equal(saved.Revision!.Value, (await svc.GetProgressAsync(id, v, "a")).Revision!.Value);
    Equal("Good", (await svc.GetProgressAsync(id, v, "a")).Answers.GetProperty("service").GetProperty("comment").GetString()!);
    Equal(false, (await svc.GetProgressAsync(id, v, "b")).Revision.HasValue);
    var other = await new ApplicationRegistry(fixture.Factory).RegisterAsync("Z", "Other");
    var foreign = new SurveyService(fixture.Factory, new(other.Id));
    await Throws<KeyNotFoundException>(() => foreign.GetProgressAsync(id, v, "a"));
    await Throws<KeyNotFoundException>(() => foreign.SaveStepAsync(id, v, "a", first));
    await Throws<SurveyConflictException>(() => svc.SaveStepAsync(id, v, "a", first));
    var newer = await svc.SaveStepAsync(id, v, "a", first with { Revision = saved.Revision });
    await Throws<SurveyConflictException>(() => svc.SubmitDraftAsync(id, v, "a", Answers(), saved.Revision));
    await Throws<SurveyConflictException>(() => svc.SubmitAsync(id, v, "a", Answers()));
    await Throws<ArgumentException>(() => svc.SubmitDraftAsync(id, v, "a", partial, newer.Revision));
    var receipt = await svc.SubmitDraftAsync(id, v, "a", Answers(), newer.Revision);
    Equal(receipt, await svc.SubmitDraftAsync(id, v, "a", Answers(), newer.Revision));
    Equal(receipt.Id, (await svc.GetProgressAsync(id, v, "a")).ReceiptId!.Value);
    await Throws<SurveyConflictException>(() => svc.SaveStepAsync(id, v, "a", first));
    await using var db = fixture.Factory.CreateDbContext();
    Equal(0, await db.Drafts.CountAsync());
    Equal(1, await db.Responses.CountAsync());
});
await Run("relational round-trip preserves lifecycle and historical schema", async () =>
{
    await using var fixture = await Fixture.Create();
    var service = fixture.Service;
    var survey = await service.CreateAsync("Original", Schema());
    var first = survey.Versions[0].Id;
    survey = await service.PublishAsync(survey.Id, survey.Revision, first);
    survey = await service.StartRevisionAsync(survey.Id, survey.Revision);
    var second = survey.Versions[1].Id;
    survey = await service.EditDraftAsync(survey.Id, survey.Revision, second, "Changed", Schema());
    survey = await service.PublishAsync(survey.Id, survey.Revision, second);
    var loaded = await service.GetAsync(survey.Id);
    Equal(SurveyVersionStatus.Closed, loaded.Versions[0].Status);
    Equal("Original", loaded.Versions[0].Title);
    Equal("Changed", loaded.Versions[1].Title);
    Equal(2, loaded.Versions[1].Number);
    await Throws<InvalidOperationException>(() => service.EditDraftAsync(loaded.Id, loaded.Revision, first, "Illegal", Schema()));
});
await Run("stale administrator token cannot overwrite a newer edit", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Original", Schema());
    await fixture.Service.EditDraftAsync(survey.Id, survey.Revision, survey.Versions[0].Id, "Winner", Schema());
    await Throws<DbUpdateConcurrencyException>(() => fixture.Service.EditDraftAsync(survey.Id, survey.Revision, survey.Versions[0].Id, "Loser", Schema()));
    Equal("Winner", (await fixture.Service.GetAsync(survey.Id)).Versions[0].Title);
});
await Run("invalid answers and draft submissions leave no response", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Original", Schema());
    var version = survey.Versions[0].Id;
    await Throws<InvalidOperationException>(() => fixture.Service.SubmitAsync(survey.Id, version, "user1", Answers()));
    survey = await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    await Throws<ArgumentException>(() => fixture.Service.SubmitAsync(survey.Id, version, "user1", JsonSerializer.SerializeToElement(new { })));
    await using var db = fixture.Factory.CreateDbContext();
    Equal(0, await db.Responses.CountAsync());
});
await Run("identical retry returns receipt, different response conflicts, closure preserves receipt", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Original", Schema());
    var version = survey.Versions[0].Id;
    survey = await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    var receipt = await fixture.Service.SubmitAsync(survey.Id, version, "user1", Answers());
    Equal(receipt, await fixture.Service.SubmitAsync(survey.Id, version, "user1", Answers()));
    await Throws<InvalidOperationException>(() => fixture.Service.SubmitAsync(survey.Id, version, "user1", Answers("Changed")));
    survey = await fixture.Service.GetAsync(survey.Id);
    await fixture.Service.CloseAsync(survey.Id, survey.Revision, version);
    Equal(receipt, await fixture.Service.SubmitAsync(survey.Id, version, "user1", Answers()));
    await Throws<InvalidOperationException>(() => fixture.Service.SubmitAsync(survey.Id, version, "user2", Answers()));
    await using var db = fixture.Factory.CreateDbContext();
    Equal(1, await db.Responses.CountAsync());
});
await Run("database unique constraint rejects a bypassed duplicate response", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Original", Schema());
    var version = survey.Versions[0].Id;
    await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    await fixture.Service.SubmitAsync(survey.Id, version, "user1", Answers());
    await using var db = fixture.Factory.CreateDbContext();
    db.Responses.Add(new ResponseRow { Id = Guid.NewGuid(), VersionId = version, SubjectId = "user1", AnswersJson = Answers().GetRawText(), SubmittedAt = DateTimeOffset.UtcNow });
    await Throws<DbUpdateException>(() => db.SaveChangesAsync());
});
await Run("answers leave an open draft editable and concurrent respondents retain their own receipts", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Active", Schema());
    var version = survey.Versions.Single().Id;
    survey = await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    var draft = await fixture.Service.StartRevisionAsync(survey.Id, survey.Revision);
    var gate = new BeforeTransaction(() => fixture.Service.SubmitAsync(survey.Id, version, "second", Answers("Other")));
    var first = new SurveyService(fixture.WithInterceptor(gate), fixture.Scope);
    var receipt = await first.SubmitAsync(survey.Id, version, "first", Answers());
    Equal(draft.Revision, (await fixture.Service.GetAsync(survey.Id)).Revision);
    var edited = await fixture.Service.EditDraftAsync(survey.Id, draft.Revision, draft.Versions.Last().Id, "Updated", Schema());
    Equal("Updated", edited.Versions.Last().Title);
    await using var db = fixture.Factory.CreateDbContext();
    Equal(2, await db.Responses.CountAsync());
    Equal(receipt.Id, (await db.Responses.SingleAsync(r => r.SubjectId == "first")).Id);
});
await Run("two identical submissions racing before insert return the same receipt", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Retry", Schema());
    var version = survey.Versions.Single().Id;
    await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    ResponseReceipt? first = null;
    var gate = new BeforeTransaction(async () =>
        first = await fixture.Service.SubmitAsync(survey.Id, version, "same", Answers()));
    var service = new SurveyService(fixture.WithInterceptor(gate), fixture.Scope);
    var second = await service.SubmitAsync(survey.Id, version, "same", Answers());
    Equal(first, second);
    await using var db = fixture.Factory.CreateDbContext();
    Equal(1, await db.Responses.CountAsync());
});
await Run("closure between read and save rolls back the racing response", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Original", Schema());
    var version = survey.Versions[0].Id;
    survey = await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    var gate = new BeforeTransaction(async () => { await fixture.Service.CloseAsync(survey.Id, survey.Revision, version); });
    var racingService = new SurveyService(fixture.WithInterceptor(gate), fixture.Scope);
    await Throws<DbUpdateConcurrencyException>(() => racingService.SubmitAsync(survey.Id, version, "user1", Answers()));
    await using var db = fixture.Factory.CreateDbContext();
    Equal(0, await db.Responses.CountAsync());
    Equal(SurveyVersionStatus.Closed, (await fixture.Service.GetAsync(survey.Id)).Versions[0].Status);
});
await Run("SQL Server model generates concurrency column and unique response index", () =>
{
    using var db = new SurveyDbContext(new DbContextOptionsBuilder<SurveyDbContext>().UseSqlServer("Server=localhost;Database=SurveyModelOnly;Integrated Security=true;TrustServerCertificate=true").Options);
    var script = db.Database.GenerateCreateScript();
    if (!script.Contains("CREATE UNIQUE INDEX [IX_SurveyResponses_VersionId_SubjectId]") || !script.Contains("[Revision] uniqueidentifier"))
        throw new Exception("SQL Server mapping is incomplete.");
    return Task.CompletedTask;
});
await Run("SQL Server migration matches model and generates idempotent deployment SQL", () =>
{
    using var db = new SurveyDbContext(new DbContextOptionsBuilder<SurveyDbContext>().UseSqlServer("Server=localhost;Database=SurveyModelOnly;Integrated Security=true;TrustServerCertificate=true").Options);
    if (db.Database.HasPendingModelChanges()) throw new Exception("Migration snapshot is stale.");
    var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
    if (!script.Contains("InitialSurveyStorage") || !script.Contains("Latin1_General_100_BIN2") || !script.Contains("IF NOT EXISTS") || !script.Contains("LEGACY_UNASSIGNED"))
        throw new Exception("Migration script is incomplete.");
    return Task.CompletedTask;
});
await Run("X cannot read, mutate, list or submit Y surveys", async () =>
{
    await using var fixture = await Fixture.Create();
    var y = await new ApplicationRegistry(fixture.Factory).RegisterAsync("Y", "Y Application");
    var serviceY = new SurveyService(fixture.Factory, new(y.Id) { AllowUnassigned = true });
    var survey = await serviceY.CreateAsync("Only Y", Schema());
    var version = survey.Versions[0].Id;
    await serviceY.PublishAsync(survey.Id, survey.Revision, version);
    Equal(0, (await fixture.Service.ListAsync()).Count);
    Equal(1, (await serviceY.ListAsync()).Count);
    await Throws<KeyNotFoundException>(() => fixture.Service.GetAsync(survey.Id));
    await Throws<KeyNotFoundException>(() => fixture.Service.GetPublishedAsync(survey.Id));
    await Throws<KeyNotFoundException>(() => fixture.Service.EditDraftAsync(survey.Id, survey.Revision, version, "Hijacked", Schema()));
    await Throws<KeyNotFoundException>(() => fixture.Service.PublishAsync(survey.Id, survey.Revision, version));
    await Throws<KeyNotFoundException>(() => fixture.Service.StartRevisionAsync(survey.Id, survey.Revision));
    await Throws<KeyNotFoundException>(() => fixture.Service.CloseAsync(survey.Id, survey.Revision, version));
    await Throws<KeyNotFoundException>(() => fixture.Service.SubmitAsync(survey.Id, version, "123", Answers()));
    await serviceY.SubmitAsync(survey.Id, version, "123", Answers());
    var own = await fixture.Service.CreateAsync("Only X", Schema());
    await fixture.Service.PublishAsync(own.Id, own.Revision, own.Versions[0].Id);
    await fixture.Service.SubmitAsync(own.Id, own.Versions[0].Id, "123", Answers());
    await using var db = fixture.Factory.CreateDbContext();
    Equal(2, await db.Responses.CountAsync());
});
await Run("unknown application and duplicate normalized code are rejected", async () =>
{
    await using var fixture = await Fixture.Create();
    var unknown = new SurveyService(fixture.Factory, new(Guid.NewGuid()));
    await Throws<KeyNotFoundException>(() => unknown.CreateAsync("Unknown", Schema()));
    await Throws<DbUpdateException>(() => new ApplicationRegistry(fixture.Factory).RegisterAsync(" x ", "Duplicate"));
});
await Run("disabled applications cannot create, list, read or submit", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("X Survey", Schema());
    await using (var db = fixture.Factory.CreateDbContext())
    {
        var application = await db.Applications.SingleAsync(a => a.Id == fixture.Scope.ApplicationId);
        application.IsEnabled = false;
        await db.SaveChangesAsync();
    }
    await Throws<KeyNotFoundException>(() => fixture.Service.CreateAsync("Disabled", Schema()));
    await Throws<KeyNotFoundException>(() => fixture.Service.ListAsync());
    await Throws<KeyNotFoundException>(() => fixture.Service.GetAsync(survey.Id));
    await Throws<KeyNotFoundException>(() => fixture.Service.SubmitAsync(survey.Id, survey.Versions[0].Id, "123", Answers()));
});
await Run("report counts, paging, CSV escaping and application isolation", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Report", Schema());
    var version = survey.Versions[0].Id;
    await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    await fixture.Service.SubmitAsync(survey.Id, version, "=FORMULA", Answers());
    var reporting = new SurveyReporting(fixture.Factory, fixture.Scope);
    var statistics = await reporting.GetStatisticsAsync(survey.Id, version);
    Equal(1L, statistics.Responses);
    Equal(1L, statistics.Questions.Single(q => q.Key == "service.selection").Choices["yes"]);
    var page = await reporting.GetResponsesAsync(survey.Id, version);
    Equal(1L, page.Total);
    if (!SurveyReporting.ToCsv(page).Contains("'=FORMULA")) throw new Exception("CSV formula was not neutralized.");
    Equal(0, (await reporting.GetResponsesAsync(survey.Id, version, 1)).Items.Count);
    var other = new SurveyReporting(fixture.Factory, new(Guid.NewGuid()));
    await Throws<KeyNotFoundException>(() => other.GetStatisticsAsync(survey.Id, version));
    await Throws<KeyNotFoundException>(() => other.GetResponsesAsync(survey.Id, version));
});
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SURVEY_TEST_SQLSERVER")))
{
    await Run("parallel SQL submissions commit one receipt and retry converges", async () =>
    {
        await using var fixture = await Fixture.Create();
        var survey = await fixture.Service.CreateAsync("Race", Schema());
        var version = survey.Versions[0].Id;
        await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
        var arrivals = 0;
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task WaitForBoth()
        {
            if (Interlocked.Increment(ref arrivals) == 2) barrier.TrySetResult();
            await barrier.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        async Task<ResponseReceipt> Submit()
        {
            var service = new SurveyService(fixture.WithInterceptor(new BeforeSave(WaitForBoth)), fixture.Scope);
            return await service.SubmitAsync(survey.Id, version, "same-user", Answers());
        }
        var results = await Task.WhenAll(Submit(), Submit());
        Equal(results[0], results[1]);
        var receipt = await fixture.Service.SubmitAsync(survey.Id, version, "same-user", Answers());
        await using var db = fixture.Factory.CreateDbContext();
        Equal(receipt.Id, (await db.Responses.SingleAsync()).Id);
    });
    await Run("parallel SQL step saves never overwrite the winning revision", async () =>
    {
        await using var fixture = await Fixture.Create();
        var survey = await fixture.Service.CreateAsync("Step race", Schema());
        var version = survey.Versions[0].Id;
        await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
        var arrivals = 0;
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task WaitForBoth()
        {
            if (Interlocked.Increment(ref arrivals) == 2) barrier.TrySetResult();
            await barrier.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        async Task<SurveyProgress?> Save(string comment)
        {
            var service = new SurveyService(fixture.WithInterceptor(new BeforeSave(WaitForBoth)), fixture.Scope);
            var step = new SaveSurveyStep(null, 0, 1, JsonSerializer.SerializeToElement(
                new { service = new { selection = "yes", comment } }));
            try { return await service.SaveStepAsync(survey.Id, version, "same-user", step); }
            catch (SurveyConflictException) { return null; }
        }
        var results = await Task.WhenAll(Save("First"), Save("Second"));
        var winner = results.Single(x => x is not null)!;
        Equal(1, results.Count(x => x is null));
        Equal(winner.Revision!.Value, (await fixture.Service.GetProgressAsync(survey.Id, version, "same-user")).Revision!.Value);
        await using var db = fixture.Factory.CreateDbContext();
        Equal(1, await db.Drafts.CountAsync());
    });
}
Console.WriteLine($"Passed {count} persistence tests.");

async Task Run(string name, Func<Task> test) { await test(); count++; Console.WriteLine($"PASS {name}"); }
static JsonElement Schema() { using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-comment.schema.json"))); return doc.RootElement.Clone(); }
static JsonElement Answers(string comment = "Good") => JsonSerializer.SerializeToElement(new { service = new { selection = "yes", comment }, features = new { selection = new { speed = true }, comment = "" } });
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
static async Task Throws<T>(Func<Task> action) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception($"Expected {typeof(T).Name}."); }

sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => Now;
}
sealed class ContextFactory(DbContextOptions<SurveyDbContext> options) : IDbContextFactory<SurveyDbContext>
{
    public SurveyDbContext CreateDbContext() => new(options);
}
sealed class Fixture(string connectionString, bool sqlServer) : IAsyncDisposable
{
    private static DbContextOptionsBuilder<SurveyDbContext> Options(string connection, bool sql) => sql
        ? new DbContextOptionsBuilder<SurveyDbContext>().UseSqlServer(connection)
        : new DbContextOptionsBuilder<SurveyDbContext>().UseSqlite(connection);
    public ContextFactory Factory { get; } = new(Options(connectionString, sqlServer).Options);
    public ApplicationScope Scope { get; private set; } = null!;
    public SurveyService Service => new(Factory, Scope);
    public ContextFactory WithInterceptor(IInterceptor interceptor) => new(Options(connectionString, sqlServer).AddInterceptors(interceptor).Options);
    public static async Task<Fixture> Create()
    {
        var sql = Environment.GetEnvironmentVariable("SURVEY_TEST_SQLSERVER");
        // Always override the catalog: cleanup can only delete this test's fresh database.
        var connection = string.IsNullOrWhiteSpace(sql)
            ? new SqliteConnectionStringBuilder { DataSource = Path.Combine(Path.GetTempPath(), $"survey-{Guid.NewGuid():N}.db"), Pooling = false }.ToString()
            : new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(sql) { InitialCatalog = $"SurveyTest_{Guid.NewGuid():N}", Pooling = false }.ToString();
        var fixture = new Fixture(connection, !string.IsNullOrWhiteSpace(sql));
        await using var db = fixture.Factory.CreateDbContext();
        if (!string.IsNullOrWhiteSpace(sql)) await db.Database.MigrateAsync(); else await db.Database.EnsureCreatedAsync();
        var application = await new ApplicationRegistry(fixture.Factory).RegisterAsync("X", "X Application");
        fixture.Scope = new(application.Id) { AllowUnassigned = true };
        return fixture;
    }
    public async ValueTask DisposeAsync() { await using var db = Factory.CreateDbContext(); await db.Database.EnsureDeletedAsync(); }
}
sealed class BeforeSave(Func<Task> callback) : SaveChangesInterceptor
{
    private bool invoked;
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (!invoked) { invoked = true; await callback(); }
        return result;
    }
}

sealed class BeforeTransaction(Func<Task> callback) : DbTransactionInterceptor
{
    private bool invoked;
    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        if (!invoked) { invoked = true; await callback(); }
        return result;
    }
}
