using System.Text.Json;
using Survey.Core;

internal sealed class TrustedRule : ISurveyRuleExtension
{
    public SurveyRuleTarget Target { get; set; } = new(Guid.NewGuid(), null, Guid.NewGuid(), Guid.NewGuid());
    public int Calls { get; private set; }

    public Task<AnswerIssue[]> ValidateAsync(JsonElement answers, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        return Task.FromResult<AnswerIssue[]>(answers.GetProperty("service").GetProperty("comment").GetString() switch
        {
            "Broken" => throw new ArgumentException("Internal failure"),
            "Reject" => [new("service.comment", "Açıklamayı kontrol edin.")],
            _ => []
        });
    }
}
