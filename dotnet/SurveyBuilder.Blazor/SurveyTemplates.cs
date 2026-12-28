using System.Text.Json;

namespace SurveyBuilder.Blazor;

public sealed record SurveyFieldContext(string Id, string Path, string Label, bool Required,
    JsonElement Field, string Value, Func<string,Task> SetValue,
    Func<string,bool> Selected, Func<string,bool,Task> SetChoice)
{
    /// <summary>Optional ID of the helper text to reference with aria-describedby.</summary>
    public string? DescriptionId { get; init; }
}

public sealed record SurveyStepContext(int Number, int Total, Action Previous, Func<Task> Next);

public enum SurveyRunnerMode { Page, Dialog }
