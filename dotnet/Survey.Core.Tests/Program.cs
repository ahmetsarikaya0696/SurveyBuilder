using System.Text.Json;
using Survey.Core;

var count = 0;
Run("publication freezes schema and title", () =>
{
    var survey = NewSurvey();
    var id = survey.Versions[0].Id;
    survey.Publish(id, _ => { });
    Throws<InvalidOperationException>(() => survey.EditDraft(id, "Changed", Schema()));
    Equal("Original", survey.Versions[0].Title);
    Equal(SurveyVersionStatus.Published, survey.Versions[0].Status);
});
Run("new publication closes previous version without rewriting history", () =>
{
    var survey = NewSurvey();
    survey.Publish(survey.Versions[0].Id, _ => { });
    var previous = survey.Versions[0];
    var draft = survey.StartRevision();
    survey.EditDraft(draft.Id, "Revision", Schema());
    survey.Publish(draft.Id, _ => { });
    Equal(2, survey.Versions[1].Number);
    Equal(SurveyVersionStatus.Closed, survey.Versions[0].Status);
    Equal(previous.Title, survey.Versions[0].Title);
    Equal(previous.PublishedAt, survey.Versions[0].PublishedAt);
});
Run("failed validation leaves previous publication and draft intact", () =>
{
    var survey = NewSurvey();
    survey.Publish(survey.Versions[0].Id, _ => { });
    var draft = survey.StartRevision();
    Throws<ArgumentException>(() => survey.Publish(draft.Id, _ => throw new ArgumentException("Invalid schema")));
    Equal(SurveyVersionStatus.Published, survey.Versions[0].Status);
    Equal(SurveyVersionStatus.Draft, survey.Versions[1].Status);
});
Run("draft duplication and invalid transitions fail", () =>
{
    var survey = NewSurvey();
    var id = survey.Versions[0].Id;
    Throws<InvalidOperationException>(() => survey.StartRevision());
    Throws<InvalidOperationException>(() => survey.Close(id));
    Throws<KeyNotFoundException>(() => survey.Close(Guid.NewGuid()));
    survey.Publish(id, _ => { });
    Throws<InvalidOperationException>(() => survey.Publish(id, _ => { }));
    survey.Close(id);
    Throws<InvalidOperationException>(() => survey.EditDraft(id, "Changed", Schema()));
});
Run("schema outlives caller document and snapshots cannot mutate aggregate", () =>
{
    SurveyDefinition survey;
    using (var document = JsonDocument.Parse("{\"components\":[]}"))
        survey = new("Original", document.RootElement);
    Equal(JsonValueKind.Array, survey.Versions[0].Schema.GetProperty("components").ValueKind);
    var snapshots = (SurveyVersionSnapshot[])survey.Versions;
    snapshots[0] = snapshots[0] with { Title = "Changed" };
    Equal("Original", survey.Versions[0].Title);
});
Console.WriteLine($"Passed {count} domain tests.");

void Run(string name, Action test) { test(); count++; Console.WriteLine($"PASS {name}"); }
static SurveyDefinition NewSurvey() => new("Original", Schema());
static JsonElement Schema() => JsonSerializer.SerializeToElement(new { components = Array.Empty<object>() });
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}.");
}
static void Throws<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}
