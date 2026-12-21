using System.Globalization;
using System.Reflection;
using System.Text.Json;
using FluentValidation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Survey.Core;

namespace Survey.RuleWorker;

public interface ICompiledRule
{
    Task<AnswerIssue[]> ValidateAsync(JsonElement answers);
}

internal static class RuleCompiler
{
    private const string Adapter = """
        using Survey.Core;
        using Survey.RuleWorker;
        using System.Text.Json;
        namespace SurveyModel {
            public sealed class __Entry : ICompiledRule {
                public async Task<AnswerIssue[]> ValidateAsync(JsonElement answers) {
                    AbstractValidator<Answers> validator = new global::SurveyValidator();
                    var result = await validator.ValidateAsync(new Answers(answers), options => options.IncludeAllRuleSets());
                    return result.Errors.Take(50).Select(e => new AnswerIssue(e.PropertyName, e.ErrorMessage)).ToArray();
                }
            }
        }
        """;

    public static RuleOutput Compile(JsonElement schema, string source)
    {
        SurveyContract.ValidateSchema(schema);
        if (source.Length > RuleFeedback.MaxSourceLength)
            return new([new("FV1000", "Validator metni çok uzun.", 1, 1, true)], []);
        var options = new CSharpParseOptions(LanguageVersion.CSharp12);
        var author = CSharpSyntaxTree.ParseText(source, options, "SurveyValidator.cs");
        var model = CSharpSyntaxTree.ParseText(RuleModel.Generate(schema), options, "Answers.g.cs");
        var adapter = CSharpSyntaxTree.ParseText(Adapter, options, "Entry.g.cs");
        var compilation = CSharpCompilation.Create("SurveyRules",
            [model, author, adapter], References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable, deterministic: true));
        using var assembly = new MemoryStream();
        var result = compilation.Emit(assembly);
        var diagnostics = result.Diagnostics
            .Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Where(d => d.Location.SourceTree == author || d.Severity == DiagnosticSeverity.Error)
            .OrderByDescending(d => d.Severity).ThenBy(d => d.Location.SourceSpan.Start)
            .Take(60).Select(d => ToDiagnostic(d, author)).ToArray();
        return new(diagnostics, [], result.Success ? assembly.ToArray() : null);
    }

    private static RuleDiagnostic ToDiagnostic(Diagnostic diagnostic, SyntaxTree author)
    {
        if (diagnostic.Location.SourceTree != author)
            return new("FV1001", "Parametresiz oluşturulabilen SurveyValidator : AbstractValidator<Answers> sınıfı gerekli.", 1, 1, true);
        var start = diagnostic.Location.GetLineSpan().StartLinePosition;
        return new(diagnostic.Id, diagnostic.GetMessage(CultureInfo.InvariantCulture), start.Line + 1, start.Character + 1,
            diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static IEnumerable<MetadataReference> References()
    {
        // The shared framework directory also contains native libraries (coreclr, clrjit, ...).
        // TRUSTED_PLATFORM_ASSEMBLIES lists only managed assemblies, so native DLLs never reach Roslyn.
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var frameworkPrefix = framework + Path.DirectorySeparatorChar;
        var trusted = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)?
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        return trusted
            .Where(p => p.StartsWith(frameworkPrefix, StringComparison.OrdinalIgnoreCase))
            .Concat([typeof(AbstractValidator<>).Assembly.Location, typeof(AnswerIssue).Assembly.Location, typeof(RuleCompiler).Assembly.Location])
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(p => MetadataReference.CreateFromFile(p));
    }

    public static async Task<AnswerIssue[]> Execute(byte[] image, JsonElement answers)
    {
        var entry = Assembly.Load(image).GetType("SurveyModel.__Entry", throwOnError: true)!;
        var validator = (ICompiledRule)Activator.CreateInstance(entry)!;
        return await validator.ValidateAsync(answers);
    }
}
