using System.Text.Json;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SurveyBuilder.Mvc.Models;

// A browser strips CR/LF from inputs, normalises textarea line endings and can replace
// control characters. Mark only affected values so ordinary regex escapes stay literal.
internal sealed class EditorText : IModelBinder
{
    private const string Prefix = "json:";

    internal static string? Encode(string? text) =>
        text != null && (text.StartsWith(Prefix, StringComparison.Ordinal) || text.Any(char.IsControl))
            ? Prefix + JsonSerializer.Serialize(text)
            : text;

    internal static int MaxLength(int characters) => Prefix.Length + 2 + 6 * characters;

    internal static string Decode(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return text;
        try
        {
            return JsonSerializer.Deserialize<string>(text.AsSpan(Prefix.Length)) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ArgumentException("json: ile başlayan metinleri çift tırnak içinde geçerli bir JSON dizesi olarak yazın.");
        }
    }

    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;
        context.ModelState.SetModelValue(context.ModelName, value);
        var text = value.FirstValue;
        try
        {
            if (!string.IsNullOrEmpty(text)) text = Decode(text);
        }
        catch (ArgumentException e)
        {
            context.ModelState.AddModelError(context.ModelName, e.Message);
        }
        context.Result = ModelBindingResult.Success(string.IsNullOrWhiteSpace(text) ? null : text);
        return Task.CompletedTask;
    }
}
