using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Survey.Core;
using Survey.Persistence;

var count = 0;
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
await Run("closure between read and save rolls back the racing response", async () =>
{
    await using var fixture = await Fixture.Create();
    var survey = await fixture.Service.CreateAsync("Original", Schema());
    var version = survey.Versions[0].Id;
    survey = await fixture.Service.PublishAsync(survey.Id, survey.Revision, version);
    var gate = new BeforeSave(async () => { await fixture.Service.CloseAsync(survey.Id, survey.Revision, version); });
    var racingService = new SurveyService(fixture.WithInterceptor(gate));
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
    if (!script.Contains("InitialSurveyStorage") || !script.Contains("Latin1_General_100_BIN2") || !script.Contains("IF NOT EXISTS"))
        throw new Exception("Migration script is incomplete.");
    return Task.CompletedTask;
});
Console.WriteLine($"Passed {count} persistence tests.");

async Task Run(string name, Func<Task> test) { await test(); count++; Console.WriteLine($"PASS {name}"); }
static JsonElement Schema() { using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-comment.schema.json"))); return doc.RootElement.Clone(); }
static JsonElement Answers(string comment = "Good") => JsonSerializer.SerializeToElement(new { service = new { selection = "yes", comment }, features = new { selection = new { speed = true }, comment = "" } });
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
static async Task Throws<T>(Func<Task> action) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception($"Expected {typeof(T).Name}."); }

sealed class ContextFactory(DbContextOptions<SurveyDbContext> options) : IDbContextFactory<SurveyDbContext>
{
    public SurveyDbContext CreateDbContext() => new(options);
}
sealed class Fixture(string connectionString) : IAsyncDisposable
{
    public ContextFactory Factory { get; } = new(new DbContextOptionsBuilder<SurveyDbContext>().UseSqlite(connectionString).Options);
    public SurveyService Service => new(Factory);
    public ContextFactory WithInterceptor(IInterceptor interceptor) => new(new DbContextOptionsBuilder<SurveyDbContext>().UseSqlite(connectionString).AddInterceptors(interceptor).Options);
    public static async Task<Fixture> Create()
    {
        var fixture = new Fixture(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Path.GetTempPath(), $"survey-{Guid.NewGuid():N}.db"), Pooling = false }.ToString());
        await using var db = fixture.Factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();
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
