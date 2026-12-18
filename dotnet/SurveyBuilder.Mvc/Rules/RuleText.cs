using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using SurveyBuilder.Client;

namespace SurveyBuilder.Mvc.Rules;

internal static partial class RuleText
{
    internal const string Starter = """
        public sealed class SurveyValidator : AbstractValidator<Answers>
        {
            public SurveyValidator()
            {
                // Anket alanlarından bir kural ekleyin veya burada C# yazın.
            }
        }
        """;

    internal sealed record Piece(string Text, string? Style);
    internal sealed record Analysis(SyntaxNode Root, RuleDiagnostic[] Diagnostics, List<Piece> Pieces, int LineCount);

    internal static Analysis Parse(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12));
        var root = tree.GetRoot();
        var diagnostics = tree.GetDiagnostics().Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Take(60).Select(d =>
            {
                var start = d.Location.GetLineSpan().StartLinePosition;
                return new RuleDiagnostic(d.Id, d.GetMessage(), start.Line + 1, start.Character + 1, d.Severity == DiagnosticSeverity.Error);
            }).ToArray();
        var pieces = new List<Piece>();
        var position = 0;
        void Color(TextSpan span, string style)
        {
            if (span.IsEmpty) return;
            if (span.Start > position) pieces.Add(new(source[position..span.Start], null));
            pieces.Add(new(source.Substring(span.Start, span.Length), style));
            position = span.End;
        }
        void Comments(SyntaxTriviaList trivia)
        {
            foreach (var t in trivia)
                if (t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                    Color(t.Span, "comment");
        }
        foreach (var token in root.DescendantTokens())
        {
            Comments(token.LeadingTrivia);
            if (SyntaxFacts.IsKeywordKind(token.Kind())) Color(token.Span, "keyword");
            else if (token.Parent is LiteralExpressionSyntax || token.IsKind(SyntaxKind.InterpolatedStringTextToken)) Color(token.Span, "literal");
            else if (token.Parent?.Parent is InvocationExpressionSyntax || token.Parent?.Parent?.Parent is InvocationExpressionSyntax)
                Color(token.Span, "method");
            Comments(token.TrailingTrivia);
        }
        if (position < source.Length) pieces.Add(new(source[position..], null));
        return new(root, diagnostics, pieces, tree.GetText().Lines.Count);
    }

    internal sealed record Completion(int Start, int Length, string[] Names);

    // Blazor supplies the edited value. Comparing the unchanged suffix identifies the end of the edit.
    // Suggestions apply to a single member in a field-selector lambda, including nested groups.
    internal static Completion? Complete(string previous, string source, RuleField[] fields)
    {
        if (previous == source) return null;
        int oldEnd = previous.Length, end = source.Length;
        while (oldEnd > 0 && end > 0 && previous[oldEnd - 1] == source[end - 1]) { oldEnd--; end--; }
        if (end == 0) return null;
        var line = source.LastIndexOf('\n', end - 1) + 1;
        Match match;
        try { match = Selector().Match(source[Math.Max(line, end - 512)..end]); }
        catch (RegexMatchTimeoutException) { return null; }
        if (!match.Success) return null;
        var prefix = match.Groups["prefix"].Value;
        var parent = match.Groups["parent"].Value.Replace("@", "");
        var names = fields.Select(f => f.Path)
            .Where(p => p.StartsWith(parent, StringComparison.Ordinal))
            .Select(p => p[parent.Length..].Split('.')[0])
            .Where(n => n.StartsWith(prefix.TrimStart('@'), StringComparison.OrdinalIgnoreCase))
            .Select(Identifier).Distinct().Order(StringComparer.Ordinal).Take(12).ToArray();
        if (names.Length == 0) return null;
        var stop = end;
        while (stop < source.Length && SyntaxFacts.IsIdentifierPartCharacter(source[stop])) stop++;
        return new(end - prefix.Length, stop - end + prefix.Length, names);
    }

    [GeneratedRegex(@"\b(?<arg>[A-Za-z_]\w*)\s*=>\s*\k<arg>\.(?<parent>(?:@?[A-Za-z_]\w*\.)*)(?<prefix>@?\w*)$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Selector();

    private static string Identifier(string key) => SyntaxFacts.GetKeywordKind(key) == SyntaxKind.None ? key : "@" + key;

    private static string Member(string path) => string.Join(".", path.Split('.').Select(Identifier));

    internal static string? Insert(string source, SyntaxNode root, RuleField field, string method, RuleField[] fields)
    {
        var constructor = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(c => c.Identifier.ValueText == "SurveyValidator")?.Members.OfType<ConstructorDeclarationSyntax>()
            .FirstOrDefault(c => c.ParameterList.Parameters.Count == 0 && !c.Modifiers.Any(SyntaxKind.StaticKeyword));
        if (constructor?.Body?.CloseBraceToken is not { IsMissing: false } close) return null;
        var path = Member(field.Path);
        var expression = method switch
        {
            "length" when field.Type == "string?" => $"RuleFor(x => x.{path}).MaximumLength(200)",
            "email" when field.Type == "string?" => $"RuleFor(x => x.{path}).EmailAddress()",
            "each" when field.Type == "string[]" => $"RuleForEach(x => x.{path}).NotEmpty()",
            _ => $"RuleFor(x => x.{path}).NotEmpty()"
        };
        if (field.Condition is { } condition)
        {
            var parent = fields.Single(f => f.Path == condition.Path);
            var member = Member(parent.Path);
            var expected = SymbolDisplay.FormatLiteral(condition.Value, quote: true);
            expression += parent.Type == "string[]"
                ? $".When(x => x.{member}.Contains({expected}))"
                : $".When(x => x.{member} == {expected})";
        }
        expression += ";";
        var lineStart = source.LastIndexOf('\n', Math.Max(close.SpanStart - 1, 0)) + 1;
        var indent = source[lineStart..close.SpanStart];
        if (indent.All(char.IsWhiteSpace)) return source.Insert(lineStart, indent + "    " + expression + "\n");
        return source.Insert(close.SpanStart, "\n        " + expression + "\n    ");
    }
}
