using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SurveyBuilder.Client;
using SurveyBuilder.Mvc.Rules;

internal static class RuleEditorChecks
{
    internal static void Run()
    {
        using var context = new TestContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var buffers = new RuleEditorBuffers();
        context.Services.AddSingleton(buffers);
        var doc = new RuleDocument(Guid.NewGuid(), 1, "Anket", true, "", [new("group.class", "string?", "Soru"), new("group.choices", "string[]", "Seçenekler")]);
        const string starter = "public class SurveyValidator : AbstractValidator<Answers>\n{\n    public SurveyValidator()\n    {\n    }\n}";
        var page = new RuleWorkspace(Guid.NewGuid(), Guid.NewGuid(), doc.Revision, doc, starter, "{}", null, null);
        var key = buffers.Open(page);
        using var editor = context.RenderComponent<RuleEditor>(p => p.Add(c => c.BufferKey, key));
        editor.Find("#field-search").Input("Soru");
        if (editor.FindAll(".fields button").Count != 1) throw new Exception("Field search failed.");
        editor.Find(".fields button").Click();
        editor.Find(".insert").Click();
        var valid = editor.Find(".syntax").TextContent.TrimEnd();
        if (!valid.Contains("RuleFor(x => x.group.@class).NotEmpty();")) throw new Exception("Keyword field did not escape.");
        editor.Find("#rule-code").Input(valid.Replace("NotEmpty();", "NotEmpty()"));
        var diagnostic = editor.Find(".problems button");
        if (!diagnostic.TextContent.Contains("CS1002") || !diagnostic.TextContent.Contains("Satır 5, sütun")) throw new Exception("Incorrect source location.");
        diagnostic.Click();
        editor.Find("#line-edit").Input("        RuleFor(x => x.group.@class).EmailAddress();");
        if (editor.FindAll(".problems button").Count != 0 || !editor.Find(".syntax").TextContent.Contains(".EmailAddress()")) throw new Exception("Line correction failed.");
        var prefix = "class V { void M() { RuleFor(x => x.group.";
        editor.Find("#rule-code").Input(prefix);
        editor.FindAll(".completions button").Single(b => b.TextContent == "@class").Click();
        if (!editor.Find(".syntax").TextContent.StartsWith(prefix + "@class")) throw new Exception("Field completion failed.");
        var conditional = doc with { Fields = [
            new("group.class", "string?", "Tercih", ["yes", "no"]),
            new("items", "string[]", "Özellikler", ["a", "b"]),
            new("details", "string?", "Açıklama") { Condition = new("group.class", "no") },
            new("other", "string?", "Diğer") { Condition = new("items", "b") }
        ] };
        var conditionalKey = buffers.Open(page with { Document = conditional });
        using var snippets = context.RenderComponent<RuleEditor>(p => p.Add(c => c.BufferKey, conditionalKey));
        foreach (var index in new[] { 2, 3 })
        {
            snippets.FindAll(".fields button").Select((element, position) => (element, position))
                .Single(item => item.position == index).element.Click();
            snippets.Find(".insert").Click();
        }
        var generated = snippets.Find(".syntax").TextContent;
        if (!generated.Contains("RuleFor(x => x.details).NotEmpty().When(x => x.group.@class == \"no\");") ||
            !generated.Contains("RuleFor(x => x.other).NotEmpty().When(x => x.items.Contains(\"b\"));") ||
            snippets.FindAll(".problems button").Count != 0) throw new Exception("Template lost a visibility condition.");
        Console.WriteLine("PASS rule templates respect single and multi-choice visibility conditions");
        Console.WriteLine("PASS rule editor filters fields, completes nested members, locates syntax errors and applies line corrections");
    }
}
