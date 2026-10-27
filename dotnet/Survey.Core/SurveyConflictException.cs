namespace Survey.Core;

/// <summary>A valid request that conflicts with the survey lifecycle or an existing response.</summary>
public sealed class SurveyConflictException(string message) : InvalidOperationException(message);
