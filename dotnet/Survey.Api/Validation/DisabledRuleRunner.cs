using Survey.Core;

namespace Survey.Api.Validation;

/// <summary>
/// Docker-free production mode for schema-only surveys.
/// Never compiles or executes tenant-provided C# source.
/// Existing published surveys containing custom C# rules are rejected on execution,
/// rather than silently bypassing their validation.
/// </summary>
internal sealed class DisabledRuleRunner : IRuleRunner
{
    public Task<RuleOutput> RunAsync(RuleJob job, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new RuleRunnerUnavailableException();
    }
}
