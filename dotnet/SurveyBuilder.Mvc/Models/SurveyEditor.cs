using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Models;

public sealed class SurveyEditor
{
    public Guid? Id { get; set; }
    public Guid VersionId { get; set; }
    public Guid Revision { get; set; }
    [Required, StringLength(200)] public string Title { get; set; } = "Yeni anket";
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
        return model;
    }
    private void Read(JsonElement fields, string parent)
    {
        foreach (var f in fields.EnumerateArray())
        {
            var item = new EditorField { Parent = parent, Key = f.GetProperty("key").GetString()!, Label = f.GetProperty("label").GetString()!, Type = f.GetProperty("type").GetString()! };
            if (f.TryGetProperty("hideLabel", out var hidden)) item.HideLabel = hidden.GetBoolean();
            if (f.TryGetProperty("rows", out var rows)) item.Rows = rows.GetInt32();
            if (f.TryGetProperty("validate", out var rules))
            {
                item.Required = rules.TryGetProperty("required", out var req) && req.GetBoolean();
                if (rules.TryGetProperty("minLength", out var min)) item.MinLength = min.GetInt32();
                if (rules.TryGetProperty("maxLength", out var max)) item.MaxLength = max.GetInt32();
            }
            if (f.TryGetProperty("values", out var values)) item.Choices = string.Join('\n', values.EnumerateArray().Select(c => c.GetProperty("value").GetString() + "|" + c.GetProperty("label").GetString()));
            if (f.TryGetProperty("conditional", out var condition)) { item.When = condition.GetProperty("when").GetString(); item.EqualsValue = condition.GetProperty("eq").GetString(); }
            Fields.Add(item);
            if (item.Type == "container") Read(f.GetProperty("components"), item.Path);
        }
    }
    public JsonElement Schema()
    {
        if (Fields.Count > 200) throw new ArgumentException("En fazla 200 alan olabilir.");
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
            foreach (var f in Fields.Where(f => (f.Parent ?? "") == parent))
            {
                visited++;
                var node = new JsonObject { ["type"] = f.Type, ["key"] = f.Key, ["label"] = f.Label, ["input"] = true, ["hideLabel"] = f.HideLabel };
                if (f.Type == "container") { node["tree"] = true; node["components"] = Build(f.Path, depth + 1); }
                else
                {
                    var rules = new JsonObject { ["required"] = f.Required }; node["validate"] = rules;
                    if (f.Type is "radio" or "selectboxes")
                    {
                        var choices = new JsonArray();
                        foreach (var line in (f.Choices ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var pair = line.Trim().Split('|', 2);
                            if (pair.Length != 2) throw new ArgumentException("Seçenekleri değer|Etiket biçiminde yazın.");
                            choices.Add(new JsonObject { ["value"] = pair[0].Trim(), ["label"] = pair[1].Trim() });
                        }
                        node["values"] = choices;
                    }
                    else { rules["minLength"] = f.MinLength; rules["maxLength"] = f.MaxLength; if (f.Type == "textarea") node["rows"] = f.Rows; }
                    if (!string.IsNullOrWhiteSpace(f.When)) node["conditional"] = new JsonObject { ["show"] = true, ["when"] = f.When, ["eq"] = f.EqualsValue };
                }
                array.Add(node);
            }
            return array;
        }
        var root = new JsonObject { ["display"] = "form", ["components"] = Build("", 0) };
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
        while (target >= 0 && target < Fields.Count && (Fields[target].Parent ?? "") != (source.Parent ?? ""))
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
        Fields = [new() { Key = "service", Label = "Hizmetten memnun kaldınız mı?", Type = "radio", Required = true, Choices = "yes|Evet\nno|Hayır" },
            new() { Key = "comment", Label = "Neyi iyileştirmeliyiz?", Type = "textarea", Required = true, When = "service", EqualsValue = "no", MaxLength = 2000 }];
    }
}
public sealed class EditorField
{
    public string? Parent { get; set; } = "";
    [Required, StringLength(100)] public string Key { get; set; } = "question";
    [Required, StringLength(2000)] public string Label { get; set; } = "Yeni soru";
    [Required] public string Type { get; set; } = "textfield";
    public bool Required { get; set; }
    public bool HideLabel { get; set; }
    public int MinLength { get; set; }
    public int MaxLength { get; set; } = 10000;
    public int Rows { get; set; } = 3;
    public string? Choices { get; set; } = "yes|Evet\nno|Hayır";
    public string? When { get; set; }
    public string? EqualsValue { get; set; }
    public string Path => string.IsNullOrEmpty(Parent) ? Key ?? "" : Parent + "." + Key;
}
