using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Rules;

public sealed record RuleRecovery(Guid SurveyId, Guid VersionId, string Source, string Sample);
public sealed record RuleDirectory(RuleSurvey[] Surveys, int Skip);
public sealed record RuleVersionList(Guid SurveyId, RuleVersion[] Versions);
public sealed record RuleWorkspace(Guid SurveyId, Guid VersionId, Guid Revision, RuleDocument Document,
    string Source, string Sample, RuleFeedback? Feedback, string? Status, bool Conflict = false)
{
    internal static string SampleTemplate(RuleField[] fields)
    {
        var root = new JsonObject();
        foreach (var field in fields)
        {
            var group = root;
            var path = field.Path.Split('.');
            foreach (var key in path[..^1]) group = (JsonObject)(group[key] ??= new JsonObject());
            group[path[^1]] = field.Type == "string[]" ? new JsonObject() : null;
        }
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}

/// <summary>İlk formu aynı sunucudaki Blazor devresine aktarır. Yetki veya API token'ı saklamaz.</summary>
public sealed class RuleEditorBuffers : IDisposable
{
    private readonly MemoryCache entries = new(new MemoryCacheOptions { SizeLimit = 16 * 1024 * 1024 });

    public string Open(RuleWorkspace state)
    {
        var key = Guid.NewGuid().ToString("N");
        var size = state.Source.Length + state.Document.Source.Length + state.Sample.Length
            + state.Document.Fields.Sum(f => f.Path.Length + f.Label.Length + 32 + (f.Choices?.Sum(c => c.Length + 8) ?? 0))
            + (state.Feedback?.Diagnostics.Sum(d => d.Message.Length + 32) ?? 0)
            + (state.Feedback?.Issues.Sum(i => i.Field.Length + i.Message.Length + 32) ?? 0);
        entries.Set(key, state, new MemoryCacheEntryOptions().SetSize(2048 + 4L * size)
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(5)));
        return key;
    }

    public RuleWorkspace? Read(string key) => entries.Get<RuleWorkspace>(key);
    internal void Release(string key) => entries.Remove(key);
    public void Dispose() => entries.Dispose();
}
