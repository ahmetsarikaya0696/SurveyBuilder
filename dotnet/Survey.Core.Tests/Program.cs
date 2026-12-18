using System.Text.Json;
using System.Text.Json.Nodes;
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
Run("legacy schema and both choice answer modes pass", () =>
{
    SurveyContract.ValidateSchema(ContractSchema());
    SurveyContract.ValidateAnswers(ContractSchema(), ValidAnswers());
    var survey = new SurveyDefinition("Contract", ContractSchema());
    survey.Publish(survey.Versions[0].Id, SurveyContract.ValidateSchema);
});
Run("schema rejects scripts, conditions, remote data and markup", () =>
{
    foreach (var property in new[] { "customConditional", "calculateValue", "logic", "data", "conditional", "html" })
    {
        var schema = JsonNode.Parse(ContractSchema().GetRawText())!;
        schema["components"]![0]![property] = "untrusted";
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(schema)));
    }
    var markup = JsonNode.Parse(ContractSchema().GetRawText())!;
    markup["components"]![0]!["label"] = "<img src=x>";
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(markup)));
});
Run("schema rejects duplicate keys and duplicate JSON properties", () =>
{
    var schema = JsonNode.Parse(ContractSchema().GetRawText())!;
    schema["components"]![1]!["key"] = "service";
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(schema)));
    using var duplicate = JsonDocument.Parse("{\"display\":\"form\",\"display\":\"form\",\"components\":[]}");
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(duplicate.RootElement));
});
Run("answers reject missing nested required fields, unknown fields and wrong types", () =>
{
    foreach (var json in new[]
    {
        "{}",
        "{\"service\":{\"selection\":\"yes\",\"comment\":\"ok\",\"extra\":1}}",
        "{\"service\":{\"selection\":\"unknown\",\"comment\":\"ok\"}}",
        "{\"service\":{\"selection\":7,\"comment\":\"ok\"}}",
        "{\"service\":{\"selection\":\"yes\",\"comment\":\"This exceeds twenty characters\"}}"
    })
    {
        using var answers = JsonDocument.Parse(json);
        Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(ContractSchema(), answers.RootElement));
    }
});
Run("checkboxes reject string booleans, unknown options and no selection", () =>
{
    foreach (var selections in new[] { "{\"speed\":\"true\"}", "{\"unknown\":true}", "{\"speed\":false}", "[]" })
    {
        var answers = JsonNode.Parse(ValidAnswers().GetRawText())!;
        answers["features"]!["selection"] = JsonNode.Parse(selections);
        Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(ContractSchema(), JsonSerializer.SerializeToElement(answers)));
    }
});
Run("schema and answers enforce size and component limits", () =>
{
    var schema = JsonNode.Parse(ContractSchema().GetRawText())!;
    var components = schema["components"]!.AsArray();
    var template = components[0]!.DeepClone();
    for (var i = 0; i < 200; i++)
    {
        var field = template.DeepClone(); field["key"] = "question" + i; components.Add(field);
    }
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(schema)));
    var answers = JsonNode.Parse(ValidAnswers().GetRawText())!;
    answers["service"]!["comment"] = new string('x', 262145);
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(ContractSchema(), JsonSerializer.SerializeToElement(answers)));
});
Run("conditional comments require selected text and reject hidden answers", () =>
{
    using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "conditional.schema.json")));
    var schema = document.RootElement;
    SurveyContract.ValidateSchema(schema);
    SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { service = new { selection = "yes", yesComment = "Fine" } }));
    SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { service = new { selection = "no", noComment = "Reason" } }));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { service = new { selection = "no" } })));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { service = new { selection = "yes", noComment = "Hidden injection" } })));
    foreach (var source in new[] { "unknown", "service.noComment" })
    {
        var bad = JsonNode.Parse(schema.GetRawText())!;
        bad["components"]![0]!["components"]![1]!["conditional"]!["when"] = source;
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(bad)));
    }
});
Run("stable identifiers reject a trailing newline", () =>
{
    var schema = JsonNode.Parse(ContractSchema().GetRawText())!;
    schema["components"]![0]!["key"] = "service\n";
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(schema)));
});
Run("hidden checkbox answers also reject duplicate properties", () =>
{
    var schema = JsonNode.Parse(ContractSchema().GetRawText())!;
    var choices = schema["components"]![1]!["components"]![0]!;
    choices["conditional"] = new JsonObject { ["show"] = true, ["when"] = "service.selection", ["eq"] = "no" };
    using var answers = JsonDocument.Parse("""
        {"service":{"selection":"yes","comment":"OK"},"features":{"selection":{"speed":false,"speed":false}}}
        """);
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(JsonSerializer.SerializeToElement(schema), answers.RootElement));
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

static JsonElement ContractSchema()
{
    using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-comment.schema.json")));
    return document.RootElement.Clone();
}
static JsonElement ValidAnswers() => JsonSerializer.SerializeToElement(new
{
    service = new { selection = "yes", comment = "İyi" },
    features = new { selection = new { speed = true, quality = false }, comment = "" }
});
