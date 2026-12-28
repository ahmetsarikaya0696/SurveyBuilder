using System.Text.Json;
using System.Text.Json.Nodes;
using Survey.Core;

var count = 0;
Run("sample survey recomputes evidence after editing a previous step", () =>
{
    using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "stepped-review.schema.json")));
    var schema = document.RootElement;
    var dates = JsonSerializer.SerializeToElement(new { start = "2026-01-01", end = "2026-01-10" });
    var noFile = JsonSerializer.SerializeToElement(new { start = "2026-01-01", end = "2026-01-10", count = "12.5", documented = "no" });
    var withFile = JsonSerializer.SerializeToElement(new { start = "2026-01-01", end = "2026-01-10", count = "12.5", documented = "yes" });
    var next = SurveyContract.ValidateStep(schema, new(null, 0, 1, dates), null, null);
    Equal("activity", next);
    var end = SurveyContract.ValidateStep(schema, new(null, 1, 1, noFile), next, dates);
    Equal("$complete", end);
    SurveyContract.ValidateSubmission(schema, noFile, end, noFile);
    var reopened = SurveyContract.ValidateStep(schema, new(null, 1, 1, withFile), end, noFile);
    Equal("evidence", reopened);
    Throws<ArgumentException>(() => SurveyContract.ValidateStep(schema, new(null, 2, 1, withFile), reopened, withFile));
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateSubmission(schema, noFile, reopened, withFile));
});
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
Run("multiple choices count true values, accept exclusive answers and reject contradictory or hidden values", () =>
{
    var schema = Json(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-limits.schema.json")));
    SurveyContract.ValidateAnswers(schema, Json("""{"channels":{"email":true,"none":false}}"""));
    SurveyContract.ValidateAnswers(schema, Json("""{"channels":{"email":true,"phone":true,"office":true},"branch":"Merkez"}"""));
    SurveyContract.ValidateAnswers(schema, Json("""{"channels":{"none":true,"office":false}}"""));
    foreach (var json in new[] {
        """{"channels":{"office":false}}""",
        """{"channels":{"email":true,"phone":true,"chat":true,"office":true}}""",
        """{"channels":{"none":true,"office":true}}""",
        """{"channels":{"none":true},"branch":"Merkez"}""",
        """{"channels":{"none":true,"none":false}}"""
    }) Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, Json(json)));
});
Run("optional nested limits distinguish silence from an incomplete answer and defer minimum to its page", () =>
{
    var schema = Json("""
        {"display":"form","components":[
          {"type":"textfield","key":"start","input":true,"label":"Başlangıç"},
          {"type":"container","key":"group","tree":true,"input":true,"label":"Grup","components":[
            {"type":"selectboxes","key":"items","input":true,"label":"Tercihler",
             "values":[{"value":"a","label":"A"},{"value":"b","label":"B"},{"value":"none","label":"Hiçbiri"}],
             "validate":{"minSelections":2,"maxSelections":2,"exclusiveValue":"none"}}]}]}
        """);
    foreach (var json in new[] { "{}", """{"group":{"items":{"a":false,"b":false}}}""",
        """{"group":{"items":{"a":true,"b":true}}}""", """{"group":{"items":{"none":true}}}""" })
        SurveyContract.ValidateAnswers(schema, Json(json));
    var partial = Json("""{"group":{"items":{"a":true,"b":false}}}""");
    var first = new SaveSurveyStep(null, 0, 1, partial);
    Equal("group", SurveyContract.ValidateStep(schema, first));
    Throws<ArgumentException>(() => SurveyContract.ValidateStep(schema, first with { Step = 1 }));
    Throws<ArgumentException>(() => SurveyContract.ValidateSubmission(schema, partial, null, null));
});
Run("impossible limits, unsafe help and rules on the wrong question type cannot be published", () =>
{
    var example = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "choice-limits.schema.json"));
    foreach (var rule in new[] { """{"minSelections":0}""", """{"maxSelections":0}""", """{"maxSelections":"2"}""",
        """{"minSelections":1.5}""", """{"minSelections":3,"maxSelections":2}""", """{"maxSelections":6}""",
        """{"exclusiveValue":"none","minSelections":5}""", """{"exclusiveValue":"other"}""", """{"exclusiveValue":false}""" })
    {
        var doc = JsonNode.Parse(example)!;
        doc["components"]![0]!["validate"] = JsonNode.Parse(rule);
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(doc)));
    }
    foreach (var text in new[] { " ", "<b>A</b>", new string('x', 2001) })
    {
        var doc = JsonNode.Parse(example)!;
        doc["components"]![0]!["help"] = text;
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(doc)));
    }
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(Json(example.Replace("selectboxes", "radio"))));
    var container = JsonNode.Parse(ContractSchema().GetRawText())!;
    container["components"]![0]!["help"] = "Grup";
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(container)));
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
Run("named steps preserve server order, enforce final save and invalidate later completions", () =>
{
    var schema = StepSchema();
    var snapshot = Json("""{"choice":"yes","amount":"20","paid":"10"}""");
    var first = new SaveSurveyStep(null, 0, 1, snapshot);
    var second = first with { Step = 1, PageSize = 200 };
    var third = second with { Step = 2 };
    var cursor = SurveyContract.ValidateStep(schema, first, null, null);
    Equal("amountStep", cursor);
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateStep(schema, second, null, null));
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateStep(schema, third, cursor, snapshot));
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateSubmission(schema, snapshot, null, null));
    cursor = SurveyContract.ValidateStep(schema, second, cursor, snapshot);
    Equal("paidStep", cursor);
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateSubmission(schema, snapshot, cursor, snapshot));
    cursor = SurveyContract.ValidateStep(schema, third, cursor, snapshot);
    SurveyContract.ValidateSubmission(schema, snapshot, cursor, snapshot);
    var other = Json("""{"choice":"yes","amount":"14","paid":"10"}""");
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateSubmission(schema, other, cursor, snapshot));
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateStep(schema, third with { Answers = other }, cursor, snapshot));
    cursor = SurveyContract.ValidateStep(schema, second with { Answers = other }, cursor, snapshot);
    Equal("paidStep", cursor);
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateSubmission(schema, other, cursor, other));
});
Run("hidden-only steps are skipped solely according to the validated choice", () =>
{
    var schema = StepSchema();
    var no = Json("""{"choice":"no"}""");
    var step = new SaveSurveyStep(null, 0, 200, no);
    var cursor = SurveyContract.ValidateStep(schema, step, null, null);
    Equal("paidStep", cursor);
    cursor = SurveyContract.ValidateStep(schema, step with { Step = 1 }, cursor, no);
    SurveyContract.ValidateSubmission(schema, no, cursor, no);
    var yes = Json("""{"choice":"yes","amount":"3","paid":"1"}""");
    Throws<SurveyStepIncompleteException>(() =>
        SurveyContract.ValidateStep(schema, step with { Step = 1, Answers = yes }, cursor, no));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, Json("""{"choice":"no","amount":"3"}""")));
});
Run("steps reject empty groups, duplicate IDs, unknown or reordered fields and omissions", () =>
{
    foreach (var replace in new (string Path, string Value)[]
    {
        ("fields","[]"), ("fields","[\"unknown\"]"), ("fields","[\"paid\"]"), ("key","\"paidStep\"")
    })
    {
        var doc = JsonNode.Parse(StepSchema().GetRawText())!;
        doc["steps"]![0]![replace.Path] = JsonNode.Parse(replace.Value);
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(doc)));
    }
    var missing = JsonNode.Parse(StepSchema().GetRawText())!;
    missing["steps"]!.AsArray().RemoveAt(2);
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(missing)));
});
Run("legacy forms retain direct submission, visible question cursor and a server progress guard", () =>
{
    var schema = ContractSchema();
    var answers = ValidAnswers();
    SurveyContract.ValidateSubmission(schema, answers, null, null);
    var step = new SaveSurveyStep(null, 0, 1, answers);
    Equal("features", SurveyContract.ValidateStep(schema, step, null, null));
    Equal("features", SurveyContract.ValidateStep(schema, step with { Step = 1 }, "features", answers));
    Throws<SurveyStepIncompleteException>(() => SurveyContract.ValidateStep(schema, step with { Step = 1 }, null, null));
});
Run("conditional requirements and decimal bounds are enforced on relevant steps and final answers", () =>
{
    var schema = StepSchema();
    var yes = Json("""{"choice":"yes"}""");
    var first = new SaveSurveyStep(null, 0, 5, yes);
    Equal("amountStep", SurveyContract.ValidateStep(schema, first));
    Throws<ArgumentException>(() => SurveyContract.ValidateStep(schema, first with { Step = 1 }));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, yes));
    foreach (var amount in new[] { "0", "100.01", "1,50", "1e1", "NaN", " 7", "3.00000000000000000000000000001" })
        Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { choice = "yes", amount, paid = "0" })));
    SurveyContract.ValidateAnswers(schema, Json("""{"choice":"yes","amount":"1.5","paid":"1.50"}"""));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, Json("""{"choice":"yes","amount":"2","paid":"3"}""")));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, Json("""{"choice":"yes","amount":"2"}""")));
});
Run("unknown, cyclic and mistyped references fail before publication", () =>
{
    foreach (var source in new[] { "choice", "unknown", "paid" })
    {
        var bad = JsonNode.Parse(StepSchema().GetRawText())!;
        bad["components"]![2]!["validate"]!["compare"]!["field"] = source;
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(bad)));
    }
    var cycle = JsonNode.Parse(StepSchema().GetRawText())!;
    cycle["components"]![1]!["validate"]!["compare"] = JsonNode.Parse("""{"op":"gte","field":"paid"}""");
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(cycle)));
    var badChoice = JsonNode.Parse(StepSchema().GetRawText())!;
    badChoice["components"]![2]!["validate"]!["requiredIf"]!["eq"] = "unknown";
    Throws<ArgumentException>(() => SurveyContract.ValidateSchema(JsonSerializer.SerializeToElement(badChoice)));
});
Run("date bounds use calendar days and reject invalid dates, culture-specific input and inverted intervals", () =>
{
    var schema = Json("""
        {"display":"form","components":[
          {"type":"date","key":"start","label":"Start","input":true,"validate":{"required":true,"min":"2024-02-01","max":"2024-02-29"}},
          {"type":"date","key":"end","label":"End","input":true,"validate":{"required":true,"compare":{"op":"gte","field":"start"}}}]}
        """);
    SurveyContract.ValidateAnswers(schema, Json("""{"start":"2024-02-29","end":"2024-02-29"}"""));
    foreach (var start in new[] { "2024-02-30", "29.02.2024", "2024-03-01", "2024-01-31", "2024-02-29T00:00" })
        Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { start, end = "2024-04-01" })));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, Json("""{"start":"2024-02-29","end":"2024-02-28"}""")));
});
Run("regex accepts bounded patterns and rejects invalid, excessive or unsupported expressions", () =>
{
    JsonElement SchemaWithRegex(string regex) => JsonSerializer.SerializeToElement(new {
        display = "form", components = new[] { new { type = "textfield", key = "code", input = true, label = "Code", validate = new { regex } } }
    });
    var schema = SchemaWithRegex("^[A-Z]{2}[0-9]{2}$");
    SurveyContract.ValidateAnswers(schema, Json("""{"code":"TR06"}"""));
    Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, Json("""{"code":"TR"}""")));
    foreach (var pattern in new[] { "[", "", new string('a', 501), "(?=x)" })
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(SchemaWithRegex(pattern)));
});
Run("file metadata can only narrow the default allowlist and the answer is a non-empty GUID", () =>
{
    var schema = Json("""
        {"display":"form","components":[
          {"type":"file","key":"attachment","label":"Attachment","input":true,
           "validate":{"required":true,"maxSizeBytes":4096,"allowedExtensions":[".pdf"]}}]}
        """);
    SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { attachment = Guid.NewGuid() }));
    var spec = SurveyContract.FileFields(schema).Single();
    Equal("attachment", spec.Key);
    Equal(4096, spec.MaxSizeBytes);
    Equal(".pdf", spec.AllowedExtensions.Single());
    foreach (var attachment in new[] { "", "name.pdf", Guid.Empty.ToString(), Guid.NewGuid().ToString("N") })
        Throws<ArgumentException>(() => SurveyContract.ValidateAnswers(schema, JsonSerializer.SerializeToElement(new { attachment })));
    foreach (var invalid in new[] { schema.GetRawText().Replace("4096","5242881"), schema.GetRawText().Replace(".pdf",".exe") })
        Throws<ArgumentException>(() => SurveyContract.ValidateSchema(Json(invalid)));
});
Run("validation observes cancellation before evaluating rules", () =>
{
    var ct = new CancellationToken(true);
    Throws<OperationCanceledException>(() => SurveyContract.ValidateSchema(StepSchema(), ct));
    Throws<OperationCanceledException>(() => SurveyContract.ValidateAnswers(StepSchema(), ValidAnswers(), ct));
    Throws<OperationCanceledException>(() => SurveyContract.ValidateStep(StepSchema(), new(null, 0, 1, ValidAnswers()), null, null, ct));
});
Console.WriteLine($"Passed {count} domain tests.");

static JsonElement Json(string source)
{
    using var doc = JsonDocument.Parse(source);
    return doc.RootElement.Clone();
}

static JsonElement StepSchema() => Json("""
    {"display":"form","components":[
      {"type":"radio","key":"choice","label":"Choice","input":true,"values":[{"label":"Yes","value":"yes"},{"label":"No","value":"no"}],"validate":{"required":true}},
      {"type":"number","key":"amount","label":"Amount","input":true,"conditional":{"show":true,"when":"choice","eq":"yes"},"validate":{"required":true,"min":"1","max":"100"}},
      {"type":"number","key":"paid","label":"Paid","input":true,"validate":{"requiredIf":{"when":"choice","eq":"yes"},"compare":{"op":"lte","field":"amount"}}}
    ],"steps":[
      {"key":"eligibility","title":"Choice","fields":["choice"]},
      {"key":"amountStep","title":"Amount","fields":["amount"]},
      {"key":"paidStep","title":"Paid","fields":["paid"]}
    ]}
    """);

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
