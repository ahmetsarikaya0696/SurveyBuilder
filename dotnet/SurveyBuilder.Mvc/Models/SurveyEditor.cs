using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Models;

public sealed class SurveyEditor
{
    public Guid? Id { get; set; }
    public Guid VersionId { get; set; }
    public Guid Revision { get; set; }
    [ModelBinder(typeof(EditorText)), Required, StringLength(200)] public string Title { get; set; } = "Yeni anket";
    public List<EditorStep> Steps { get; set; } = [];
    public List<EditorField> Fields { get; set; } = [];
    [BindNever] public string? Message { get; set; }
    [BindNever] public bool Preview { get; set; }
    [BindNever] public SurveyStatus Status { get; set; }
    [BindNever] public IReadOnlyList<SurveyVersion> History { get; set; } = [];
    public SurveyVersion? Published => History.SingleOrDefault(v => v.Status == SurveyStatus.Published);
    public static SurveyEditor From(SurveyDetails? details)
    {
        if (details is null) return new();
        var version = details.Versions.Last();
        SurveyContract.ValidateSchema(version.Schema);
        var model = new SurveyEditor { Id = details.Id, VersionId = version.Id, Revision = details.Revision, Title = version.Title, Status = version.Status, History = details.Versions };
        model.Read(version.Schema.GetProperty("components"), "");
        if (version.Schema.TryGetProperty("steps", out var steps))
        {
            var byKey = model.Fields.Where(f => string.IsNullOrEmpty(f.Parent)).ToDictionary(f => f.Key);
            foreach (var step in steps.EnumerateArray())
            {
                foreach (var key in step.GetProperty("fields").EnumerateArray())
                    byKey[key.GetString()!].Step = model.Steps.Count;
                model.Steps.Add(new() { Key = step.GetProperty("key").GetString()!, Title = step.GetProperty("title").GetString()! });
            }
        }
        return model;
    }
    private void Read(JsonElement fields, string parent)
    {
        foreach (var f in fields.EnumerateArray())
        {
            var item = new EditorField { Parent = parent, Key = f.GetProperty("key").GetString()!, Label = f.GetProperty("label").GetString()!, Type = f.GetProperty("type").GetString()! };
            if (f.TryGetProperty("help", out var help)) item.Help = help.GetString();
            if (f.TryGetProperty("hideLabel", out var hidden)) item.HideLabel = hidden.GetBoolean();
            if (f.TryGetProperty("rows", out var rows)) item.Rows = rows.GetInt32();
            if (f.TryGetProperty("validate", out var rules))
            {
                item.Required = rules.TryGetProperty("required", out var req) && req.GetBoolean();
                if (rules.TryGetProperty("minLength", out var min)) item.MinLength = min.GetInt32();
                if (rules.TryGetProperty("maxLength", out var max)) item.MaxLength = max.GetInt32();
                if (rules.TryGetProperty("minSelections", out var minSelections)) item.MinSelections = minSelections.GetInt32();
                if (rules.TryGetProperty("maxSelections", out var maxSelections)) item.MaxSelections = maxSelections.GetInt32();
                if (rules.TryGetProperty("exclusiveValue", out var exclusive)) item.ExclusiveValue = exclusive.GetString();
                if (rules.TryGetProperty("requiredIf", out var requiredIf))
                {
                    item.RequiredWhen = requiredIf.GetProperty("when").GetString();
                    item.RequiredValue = requiredIf.GetProperty("eq").GetString();
                }
                if (rules.TryGetProperty("min", out var lower)) item.Min = lower.GetString();
                if (rules.TryGetProperty("max", out var upper)) item.Max = upper.GetString();
                if (rules.TryGetProperty("regex", out var regex)) item.Regex = regex.GetString();
                if (rules.TryGetProperty("compare", out var comparison))
                {
                    item.CompareField = comparison.GetProperty("field").GetString();
                    item.CompareOperator = comparison.GetProperty("op").GetString();
                }
                if (rules.TryGetProperty("maxSizeBytes", out var bytes)) item.MaxSizeBytes = bytes.GetInt32();
                if (rules.TryGetProperty("allowedExtensions", out var extensions))
                    item.AllowedExtensions = string.Join(",", extensions.EnumerateArray().Select(e => e.GetString()));
            }
            if (f.TryGetProperty("values", out var values)) item.Choices = string.Join('\n', values.EnumerateArray().Select(c => c.GetProperty("value").GetString() + "|" + EditorText.Encode(c.GetProperty("label").GetString())));
            if (f.TryGetProperty("conditional", out var condition)) { item.When = condition.GetProperty("when").GetString(); item.EqualsValue = condition.GetProperty("eq").GetString(); }
            Fields.Add(item);
            if (item.Type == "container") Read(f.GetProperty("components"), item.Path);
        }
    }
    private IEnumerable<EditorField> Roots => Fields.Where(f => string.IsNullOrEmpty(f.Parent)).OrderBy(f => f.Step);

    internal IEnumerable<EditorField> PreviewFields(int step)
    {
        var children = Fields.ToLookup(f => f.Parent);
        IEnumerable<EditorField> Visit(EditorField field)
        {
            yield return field;
            if (field.Type == "container")
                foreach (var child in children[field.Path])
                    foreach (var nested in Visit(child)) yield return nested;
        }
        return Roots.Where(f => f.Step == step).SelectMany(Visit);
    }

    internal void MoveStep(int index, int offset)
    {
        var next = index + offset;
        if (next < 0 || next >= Steps.Count) return;
        (Steps[index], Steps[next]) = (Steps[next], Steps[index]);
        foreach (var field in Fields)
        {
            if (field.Step == index) field.Step = next;
            else if (field.Step == next) field.Step = index;
        }
    }

    internal void RemoveStep(int index)
    {
        Steps.RemoveAt(index);
        foreach (var field in Fields.Where(f => f.Step >= index)) field.Step = Math.Max(0, field.Step - 1);
    }

    public JsonElement Schema()
    {
        if (Fields.Count > 200) throw new ArgumentException("En fazla 200 alan olabilir.");
        if (Steps.Count > 200 || Roots.Any(f => f.Step < 0 || f.Step >= Math.Max(Steps.Count, 1)))
            throw new ArgumentException("Geçersiz adım numarası.");
        var paths = Fields.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        if (paths.Count != Fields.Count) throw new ArgumentException("Alan anahtarları aynı grup içinde benzersiz olmalı.");
        foreach (var f in Fields)
            if (!string.IsNullOrEmpty(f.Parent) && !Fields.Any(p => p.Path == f.Parent && p.Type == "container"))
                throw new ArgumentException($"{f.Key}: Üst grup bulunamadı.");
        var visited = 0;
        JsonArray Build(string parent, int depth)
        {
            if (depth > 5) throw new ArgumentException("En fazla beş iç içe grup olabilir.");
            var array = new JsonArray();
            foreach (var f in parent == "" ? Roots : Fields.Where(f => f.Parent == parent))
            {
                visited++;
                var node = new JsonObject { ["type"] = f.Type, ["key"] = f.Key, ["label"] = f.Label, ["input"] = true, ["hideLabel"] = f.HideLabel };
                if (f.HasSelectionRules && f.Type != "selectboxes")
                    throw new ArgumentException($"{f.Path} için çoklu seçim türünü seçin veya çoklu seçim kurallarını temizleyin.");
                if (!string.IsNullOrWhiteSpace(f.Help))
                {
                    if (f.Type == "container") throw new ArgumentException($"{f.Path} bir grup olduğu için soru açıklamasını temizleyin.");
                    node["help"] = f.Help;
                }
                if (f.Type == "container") { node["tree"] = true; node["components"] = Build(f.Path, depth + 1); }
                else
                {
                    var rules = new JsonObject { ["required"] = f.Required }; node["validate"] = rules;
                    if (f.Type is "radio" or "selectboxes")
                    {
                        var choices = new JsonArray();
                        foreach (var (value, label) in f.ReadChoices())
                            choices.Add(new JsonObject { ["value"] = value, ["label"] = label });
                        node["values"] = choices;
                        if (f.MinSelections is not null) rules["minSelections"] = f.MinSelections;
                        if (f.MaxSelections is not null) rules["maxSelections"] = f.MaxSelections;
                        if (!string.IsNullOrWhiteSpace(f.ExclusiveValue)) rules["exclusiveValue"] = f.ExclusiveValue;
                    }
                    else if (f.Type is "textfield" or "textarea")
                    {
                        rules["minLength"] = f.MinLength;
                        rules["maxLength"] = f.MaxLength;
                        if (f.Type == "textarea") node["rows"] = f.Rows;
                    }
                    if (!string.IsNullOrWhiteSpace(f.Regex)) rules["regex"] = f.Regex;
                    if (!string.IsNullOrWhiteSpace(f.Min)) rules["min"] = f.Min;
                    if (!string.IsNullOrWhiteSpace(f.Max)) rules["max"] = f.Max;
                    if (!string.IsNullOrWhiteSpace(f.CompareField) || !string.IsNullOrWhiteSpace(f.CompareOperator))
                        rules["compare"] = new JsonObject { ["field"] = f.CompareField, ["op"] = f.CompareOperator };
                    if (!string.IsNullOrWhiteSpace(f.RequiredWhen) || !string.IsNullOrWhiteSpace(f.RequiredValue))
                        rules["requiredIf"] = new JsonObject { ["when"] = f.RequiredWhen, ["eq"] = f.RequiredValue };
                    if (f.MaxSizeBytes is not null) rules["maxSizeBytes"] = f.MaxSizeBytes;
                    if (!string.IsNullOrWhiteSpace(f.AllowedExtensions))
                    {
                        var extensions = new JsonArray();
                        foreach (var ext in f.AllowedExtensions.Split(',', StringSplitOptions.TrimEntries)) extensions.Add(ext);
                        rules["allowedExtensions"] = extensions;
                    }
                    if (!string.IsNullOrWhiteSpace(f.When) || !string.IsNullOrWhiteSpace(f.EqualsValue)) node["conditional"] = new JsonObject { ["show"] = true, ["when"] = f.When, ["eq"] = f.EqualsValue };
                }
                array.Add(node);
            }
            return array;
        }
        var root = new JsonObject { ["display"] = "form", ["components"] = Build("", 0) };
        if (Steps.Count != 0)
        {
            var steps = new JsonArray();
            for (var index = 0; index < Steps.Count; index++)
            {
                var step = Steps[index];
                var keys = new JsonArray();
                foreach (var field in Roots.Where(f => f.Step == index)) keys.Add(field.Key);
                if (keys.Count == 0) throw new ArgumentException($"“{step.Title}” adımına en az bir soru veya grup ekleyin.");
                steps.Add(new JsonObject { ["key"] = step.Key, ["title"] = step.Title, ["fields"] = keys });
            }
            root["steps"] = steps;
        }
        if (visited != Fields.Count) throw new ArgumentException("Grup yollarında döngü var.");
        using var doc = JsonDocument.Parse(root.ToJsonString()); var schema = doc.RootElement.Clone();
        SurveyContract.ValidateSchema(schema); return schema;
    }
    public void Remove(int index)
    {
        var field = Fields[index];
        Fields.RemoveAt(index);
        if (field.Type == "container" && !string.IsNullOrEmpty(field.Key) &&
            !Fields.Any(f => f.Type == "container" && f.Path == field.Path))
            Fields.RemoveAll(f => f.Path?.StartsWith(field.Path + ".", StringComparison.Ordinal) == true);
    }
    internal void Move(int index, int step)
    {
        var source = Fields[index];
        var target = index + step;
        while (target >= 0 && target < Fields.Count &&
            ((Fields[target].Parent ?? "") != (source.Parent ?? "") ||
             (string.IsNullOrEmpty(source.Parent) && Fields[target].Step != source.Step)))
            target += step;
        if (target < 0 || target >= Fields.Count) return;
        (Fields[index], Fields[target]) = (Fields[target], Fields[index]);

        // Bir grubun tamamını taşı. Eksik veya yinelenmiş geçici anahtarlarda alan kaybetme.
        var children = Fields.ToLookup(f => f.Parent ?? "");
        var ordered = new List<EditorField>();
        var seen = new HashSet<EditorField>();
        void Append(string parent, int depth)
        {
            if (depth > 5) return;
            foreach (var field in children[parent])
            {
                if (!seen.Add(field)) continue;
                ordered.Add(field);
                if (field.Type == "container") Append(field.Path, depth + 1);
            }
        }
        Append("", 0);
        if (ordered.Count == Fields.Count) Fields = ordered;
    }
    public void ApplyTemplate()
    {
        Steps.Clear();
        Fields = [new() { Key = "service", Label = "Hizmetten memnun kaldınız mı?", Type = "radio", Required = true, Choices = "yes|Evet\nno|Hayır" },
            new() { Key = "comment", Label = "Neyi iyileştirmeliyiz?", Type = "textarea", Required = true, When = "service", EqualsValue = "no", MaxLength = 2000 }];
    }
}
public sealed class EditorStep
{
    [Required, StringLength(100)] public string Key { get; set; } = "";
    [ModelBinder(typeof(EditorText)), Required, StringLength(200)] public string Title { get; set; } = "";
}

public sealed class EditorField
{
    public int Step { get; set; }
    public string? RequiredWhen { get; set; }
    public string? RequiredValue { get; set; }
    public string? Min { get; set; }
    public string? Max { get; set; }
    [ModelBinder(typeof(EditorText))] public string? Regex { get; set; }
    public string? CompareField { get; set; }
    public string? CompareOperator { get; set; }
    public int? MaxSizeBytes { get; set; }
    public string? AllowedExtensions { get; set; }
    public string? Parent { get; set; } = "";
    [Required, StringLength(100)] public string Key { get; set; } = "question";
    [ModelBinder(typeof(EditorText)), Required, StringLength(2000)] public string Label { get; set; } = "Yeni soru";
    [ModelBinder(typeof(EditorText)), StringLength(2000)] public string? Help { get; set; }
    [Required] public string Type { get; set; } = "textfield";
    public bool Required { get; set; }
    public bool HideLabel { get; set; }
    public int MinLength { get; set; }
    public int MaxLength { get; set; } = 10000;
    public int Rows { get; set; } = 3;
    public string? Choices { get; set; } = "yes|Evet\nno|Hayır";
    [Range(1, 100)] public int? MinSelections { get; set; }
    [Range(1, 100)] public int? MaxSelections { get; set; }
    [StringLength(100)] public string? ExclusiveValue { get; set; }
    internal bool HasSelectionRules => MinSelections.HasValue || MaxSelections.HasValue || !string.IsNullOrWhiteSpace(ExclusiveValue);
    public string? When { get; set; }
    public string? EqualsValue { get; set; }

    internal IEnumerable<(string Value, string Label)> ReadChoices()
    {
        using var lines = new StringReader(Choices ?? "");
        while (lines.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            var pair = line.Split('|', 2);
            if (pair.Length != 2) throw new ArgumentException("Seçenekleri değer|Etiket biçiminde yazın.");
            yield return (pair[0].Trim(), EditorText.Decode(pair[1]));
        }
    }

    public string Path => string.IsNullOrEmpty(Parent) ? Key ?? "" : Parent + "." + Key;
}
