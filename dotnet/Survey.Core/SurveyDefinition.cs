using System.Text.Json;

namespace Survey.Core;

/// <summary>Lifecycle of a version. Closed versions retain their original schema.</summary>
public enum SurveyVersionStatus
{
    /// <summary>Editable and not available for responses.</summary>
    Draft,
    /// <summary>Immutable and available for responses.</summary>
    Published,
    /// <summary>Immutable and no longer accepting responses.</summary>
    Closed
}

/// <summary>An immutable snapshot of a survey version; JSON is owned by the snapshot.</summary>
public sealed record SurveyVersionSnapshot(
    Guid Id, int Number, string Title, JsonElement Schema,
    SurveyVersionStatus Status, DateTimeOffset? PublishedAt);

/// <summary>
/// Owns draft editing and publication. Persistence must save this aggregate atomically
/// with optimistic concurrency; this in-memory model is not a storage implementation.
/// </summary>
public sealed class SurveyDefinition
{
    private readonly List<SurveyVersionSnapshot> versions = [];

    /// <summary>Stable identity shared by all versions.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Returns a detached collection; callers cannot modify aggregate state.</summary>
    public IReadOnlyList<SurveyVersionSnapshot> Versions => versions.ToArray();

    /// <summary>Creates the first draft. Schema policy validation is required before publication.</summary>
    public SurveyDefinition(string title, JsonElement schema)
    {
        versions.Add(CreateDraft(1, title, schema));
    }

    // Rehydration is restricted to the persistence assembly; HTTP callers use draft commands.
    internal SurveyDefinition(Guid id, IEnumerable<SurveyVersionSnapshot> storedVersions)
    {
        Id = id;
        versions.AddRange(storedVersions.OrderBy(v => v.Number)
            .Select(v => v with { Schema = CopySchema(v.Schema) }));
        if (versions.Count == 0 || versions.Count(v => v.Status == SurveyVersionStatus.Draft) > 1 ||
            versions.Count(v => v.Status == SurveyVersionStatus.Published) > 1)
            throw new InvalidOperationException("Stored survey lifecycle is inconsistent.");
    }

    /// <summary>Edits only a draft, retaining its identity and version number.</summary>
    public void EditDraft(Guid versionId, string title, JsonElement schema)
    {
        var index = FindIndex(versionId);
        var version = versions[index];
        if (version.Status != SurveyVersionStatus.Draft)
            throw new InvalidOperationException("Published or closed versions cannot be edited.");
        versions[index] = version with { Title = ValidateTitle(title), Schema = CopySchema(schema) };
    }

    /// <summary>Copies the latest version into a new draft without changing historical versions.</summary>
    public SurveyVersionSnapshot StartRevision()
    {
        if (versions.Any(v => v.Status == SurveyVersionStatus.Draft))
            throw new InvalidOperationException("Finish the existing draft before starting a revision.");
        var latest = versions[^1];
        var draft = CreateDraft(checked(latest.Number + 1), latest.Title, latest.Schema);
        versions.Add(draft);
        return draft;
    }

    /// <summary>
    /// Validates and publishes a draft, closing any earlier published version.
    /// A throwing validator leaves all versions unchanged. Supply the server schema policy.
    /// </summary>
    public void Publish(Guid versionId, Action<JsonElement> validateSchema, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(validateSchema);
        var index = FindIndex(versionId);
        var draft = versions[index];
        if (draft.Status != SurveyVersionStatus.Draft)
            throw new InvalidOperationException("Only a draft can be published.");
        validateSchema(draft.Schema);
        var publishedAt = (clock ?? TimeProvider.System).GetUtcNow();
        for (var i = 0; i < versions.Count; i++)
            if (versions[i].Status == SurveyVersionStatus.Published)
                versions[i] = versions[i] with { Status = SurveyVersionStatus.Closed };
        versions[index] = draft with { Status = SurveyVersionStatus.Published, PublishedAt = publishedAt };
    }

    /// <summary>Closes a published version. Reopening it requires a new revision.</summary>
    public void Close(Guid versionId)
    {
        var index = FindIndex(versionId);
        if (versions[index].Status != SurveyVersionStatus.Published)
            throw new InvalidOperationException("Only a published version can be closed.");
        versions[index] = versions[index] with { Status = SurveyVersionStatus.Closed };
    }

    private int FindIndex(Guid id)
    {
        var index = versions.FindIndex(v => v.Id == id);
        return index >= 0 ? index : throw new KeyNotFoundException("Survey version was not found.");
    }

    private static SurveyVersionSnapshot CreateDraft(int number, string title, JsonElement schema) =>
        new(Guid.NewGuid(), number, ValidateTitle(title), CopySchema(schema), SurveyVersionStatus.Draft, null);

    private static string ValidateTitle(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (title.Trim().Length > 200) throw new ArgumentException("Title cannot exceed 200 characters.", nameof(title));
        return title.Trim();
    }

    private static JsonElement CopySchema(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Schema must be a JSON object.", nameof(schema));
        // A request's JsonDocument can be disposed before the aggregate is persisted.
        return schema.Clone();
    }
}
