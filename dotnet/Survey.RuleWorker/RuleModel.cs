using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;

namespace Survey.RuleWorker;

internal static class RuleModel
{
    public static string Generate(JsonElement schema)
    {
        var code = new StringBuilder("""
            global using Answers = SurveyModel.__Answers;
            global using FluentValidation;
            global using System;
            global using System.Linq;
            global using System.Collections.Generic;
            global using System.Threading;
            global using System.Threading.Tasks;
            using System.Text.Json;
            using Survey.RuleWorker;
            namespace SurveyModel {
            """);
        int typeNumber = 0;
        WriteType("__Answers", schema.GetProperty("components"));
        return code.AppendLine("}").ToString();

        void WriteType(string name, JsonElement fields)
        {
            var members = new List<(string Type, string Key, string Read)>();
            foreach (var field in fields.EnumerateArray())
            {
                var key = field.GetProperty("key").GetString()!;
                var read = $"global::Survey.RuleWorker.RuleData.Field(data, {SymbolDisplay.FormatLiteral(key, true)})";
                switch (field.GetProperty("type").GetString())
                {
                    case "container":
                        var child = "__Group" + ++typeNumber;
                        WriteType(child, field.GetProperty("components"));
                        members.Add((child, key, $"new {child}({read})"));
                        break;
                    case "selectboxes":
                        members.Add(("string[]", key, $"global::Survey.RuleWorker.RuleData.Selected({read})"));
                        break;
                    default:
                        members.Add(("string?", key, $"global::Survey.RuleWorker.RuleData.Text({read})"));
                        break;
                }
            }
            code.AppendLine($"public sealed class {name} {{");
            foreach (var member in members)
                code.AppendLine($"public {member.Type} @{member.Key} {{ get; }}");
            code.AppendLine($"public {name}(global::System.Text.Json.JsonElement data) {{");
            foreach (var member in members)
                code.AppendLine($"this.@{member.Key} = {member.Read};");
            code.AppendLine("} }");
        }
    }
}

// Yalnızca şema doğrulamasından geçmiş cevaplar modele dönüştürülür.
public static class RuleData
{
    public static JsonElement Field(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) ? value : default;

    public static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static string[] Selected(JsonElement value) => value.ValueKind == JsonValueKind.Object
        ? value.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.True).Select(p => p.Name).ToArray()
        : [];
}
