using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using SurveyBuilder.Client;
using Survey.Core;

internal static class RuleWorkflowChecks
{
    internal const string Code = """
        public sealed class SurveyValidator : AbstractValidator<Answers>
        {
            public SurveyValidator()
            {
                When(a => a.service.selection == "yes", () =>
                    RuleFor(a => a.service.comment).MustAsync(async (s, ct) =>
                    {
                        await Task.Yield();
                        return s?.StartsWith("OK", StringComparison.Ordinal) == true;
                    }).WithMessage("Açıklama OK ile başlamalı."));
                RuleSet("choices", () =>
                    RuleForEach(a => a.features.selection).NotEqual("quality").WithMessage("Kalite seçilemez."));
            }
        }
        """;
    internal static readonly string SyntaxError = Code.Replace(".WithMessage(\"Kalite seçilemez.\"));", ".WithMessage(\"Kalite seçilemez.\"))");
    internal static readonly string WrongMember = Code.Replace("a.service.comment", "a.service.typo");

    internal static async Task VerifyAsync(SurveyClient client, TestToken token, HttpClient http, JsonElement schema,
        FixtureRuleRunner? fixture)
    {
        token.Value = "X.manage";
        var survey = await client.CreateAsync("Kurallı anket", schema);
        var id = survey.Id;
        var version = survey.Versions.Single().Id;
        foreach (var identity in new[] { "X.manage", "X.respond", "Y.rules" })
        {
            token.Value = identity;
            await Reject(identity == "Y.rules" ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden, () => client.GetRulesAsync(id, version));
        }
        token.Value = "X.rules";
        Require((await client.ListRuleSurveysAsync(0)).Any(x => x.Id == id));
        Require((await client.ListRuleVersionsAsync(id)).Single().Editable);
        var doc = await client.GetRulesAsync(id, version);
        Require(doc.Source == "" && doc.Fields.Any(f => f.Path == "features.selection" && f.Type == "string[]" && f.Choices!.Contains("quality")));
        var syntax = await client.SaveRulesAsync(id, version, new(doc.Revision, SyntaxError));
        var error = syntax.Diagnostics.Single(d => d.Code == "CS1002");
        Require(error.IsError && error.Line == Array.FindIndex(SyntaxError.Split('\n'), l => l.Contains("Kalite")) + 1 && error.Column > 1);
        var wrong = await client.CheckRulesAsync(id, version, new(doc.Revision, WrongMember));
        Require(wrong.Diagnostics.Any(d => d.IsError && d.Code == "CS1061"));
        var unchanged = await client.GetRulesAsync(id, version);
        Require(unchanged.Source == "" && unchanged.Revision == doc.Revision);

        var bad = Answers("yes", "Eksik", true);
        var good = Answers("yes", "OK güzel", false);
        var conditional = await client.CheckRulesAsync(id, version, new(doc.Revision, Code, Answers("no", "Eksik", false)));
        Require(conditional.Diagnostics.All(d => !d.IsError) && conditional.Issues.Length == 0);
        var preview = await client.CheckRulesAsync(id, version, new(doc.Revision, Code, bad));
        Require(preview.Issues.Any(i => i.Field == "service.comment" && i.Message.Contains("OK")) &&
            preview.Issues.Any(i => i.Field.StartsWith("features.selection[", StringComparison.Ordinal)));
        var saved = await client.SaveRulesAsync(id, version, new(doc.Revision, Code));
        var rev = saved.SavedRevision ?? throw new Exception("A valid rule was not saved.");
        await Reject(HttpStatusCode.Conflict, () => client.SaveRulesAsync(id, version, new(doc.Revision, "")));
        token.Value = "X.manage";
        survey = await client.PublishAsync(id, version, rev);
        Require((await client.GetStatisticsAsync(id, version)).Responses == 0);
        token.Value = "X.rules";
        var published = await client.GetRulesAsync(id, version);
        Require(!published.Editable && published.Source == Code);
        await Reject(HttpStatusCode.Conflict, () => client.SaveRulesAsync(id, version, new(survey.Revision, "")));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/surveys/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "X.respond");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var publicJson = await response.Content.ReadAsStringAsync();
        Require(!publicJson.Contains("RuleFor") && !publicJson.Contains("assembly", StringComparison.OrdinalIgnoreCase));
        token.Value = "X.respond";
        try { await client.SubmitAsync(id, version, bad); throw new Exception("Invalid answers accepted."); }
        catch (SurveyAnswerException e) { Require(e.Issues.Any(i => i.Field == "service.comment")); }
        if (fixture is not null)
        {
            fixture.Unavailable = true;
            await Reject(HttpStatusCode.ServiceUnavailable, () => client.SubmitAsync(id, version, good));
            fixture.Unavailable = false;
        }
        token.Value = "X.manage";
        Require((await client.GetStatisticsAsync(id, version)).Responses == 0);
        token.Value = "X.respond";
        var receipt = await client.SubmitAsync(id, version, good);
        if (fixture is not null) fixture.Unavailable = true;
        Require((await client.SubmitAsync(id, version, good)).Id == receipt.Id);
        if (fixture is not null) fixture.Unavailable = false;

        token.Value = "X.manage";
        survey = await client.GetAsync(id);
        survey = await client.StartRevisionAsync(id, survey.Revision);
        var draft = survey.Versions.Last().Id;
        token.Value = "X.rules";
        Require((await client.GetRulesAsync(id, draft)).Source == Code);
        token.Value = "X.manage";
        survey = await client.EditAsync(id, draft, survey.Revision, "Şema değişti",
            JsonSerializer.SerializeToElement(new { display = "form", components = Array.Empty<object>() }));
        await Reject(HttpStatusCode.UnprocessableEntity, () => client.PublishAsync(id, draft, survey.Revision));
        token.Value = "X.respond";
        Require((await client.GetPublishedAsync(id)).Id == version);
        token.Value = "X.rules";
        var cleared = await client.SaveRulesAsync(id, draft, new(survey.Revision, ""));
        token.Value = "X.manage";
        await client.PublishAsync(id, draft, cleared.SavedRevision!.Value);
    }

    private static JsonElement Answers(string selection, string comment, bool quality) =>
        JsonSerializer.SerializeToElement(new { service = new { selection, comment }, features = new { selection = new { speed = true, quality } } });

    private static void Require(bool condition)
    {
        if (!condition) throw new Exception("Rule workflow assertion failed.");
    }

    private static async Task Reject(HttpStatusCode expected, Func<Task> action)
    {
        try { await action(); }
        catch (SurveyApiException e) when (e.StatusCode == expected) { return; }
        throw new Exception($"Expected HTTP {(int)expected}.");
    }
}

// TestServer can only execute the reviewed fixtures above and their compiler outputs.
// Release/SQL CI uses the production container runner for the same suite.
internal sealed class FixtureRuleRunner : IRuleRunner
{
    private readonly HashSet<string> knownImages = [];
    internal bool Unavailable { get; set; }

    public async Task<RuleOutput> RunAsync(RuleJob job, CancellationToken ct)
    {
        if (Unavailable) throw new RuleRunnerUnavailableException();
        if (job.Action == "run")
        {
            if (job.Assembly is null || !knownImages.Contains(Convert.ToHexString(SHA256.HashData(job.Assembly))))
                throw new InvalidOperationException("Unrecognized test assembly.");
        }
        else if (job.Source != RuleWorkflowChecks.Code && job.Source != RuleWorkflowChecks.SyntaxError && job.Source != RuleWorkflowChecks.WrongMember)
            throw new InvalidOperationException("Unrecognized test fixture.");

        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var worker = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Survey.RuleWorker/bin", configuration, "net10.0/Survey.RuleWorker.dll"));
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        info.ArgumentList.Add(worker);
        using var process = Process.Start(info)!;
        try
        {
            await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, job, cancellationToken: ct);
            process.StandardInput.Close();
            var output = await JsonSerializer.DeserializeAsync<RuleOutput>(process.StandardOutput.BaseStream, cancellationToken: ct)
                ?? throw new InvalidDataException();
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0) throw new Exception("Rule fixture process failed.");
            if (output.Assembly is not null) knownImages.Add(Convert.ToHexString(SHA256.HashData(output.Assembly)));
            return output;
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }
}
