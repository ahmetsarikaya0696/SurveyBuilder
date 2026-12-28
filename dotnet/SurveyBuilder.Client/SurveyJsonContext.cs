using System.Text.Json;
using System.Text.Json.Serialization;

namespace SurveyBuilder.Client;

// Source-generated metadata keeps browser transport safe under WebAssembly publish trimming.
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SurveyResponse))]
[JsonSerializable(typeof(SurveyListItem[]))]
[JsonSerializable(typeof(SurveyVersion))]
[JsonSerializable(typeof(SurveyReceipt))]
[JsonSerializable(typeof(SurveyProgress))]
[JsonSerializable(typeof(SaveSurveyStep))]
[JsonSerializable(typeof(BffAntiforgeryToken))]
[JsonSerializable(typeof(BffAnswerRequest))]
[JsonSerializable(typeof(AnswerProblem))]
internal partial class SurveyJsonContext : JsonSerializerContext;
internal sealed record BffAntiforgeryToken(string Token);
internal sealed record BffAnswerRequest(JsonElement Answers, Guid? Revision);
