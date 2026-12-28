using System.Text.Json;

#if SURVEY_CLIENT
namespace SurveyBuilder.Client;
#else
namespace Survey.Core;
#endif

/// <summary>Complete answer snapshot and zero-based page being completed. Null revision means create only.</summary>
public sealed record SaveSurveyStep(Guid? Revision, int Step, int PageSize, JsonElement Answers);

/// <summary>NextKey identifies the next named step ($complete after the last save) or a legacy visible component. Completed responses expose a receipt, never their answers.</summary>
public sealed record SurveyProgress(Guid VersionId, Guid? Revision, string? NextKey, JsonElement Answers, Guid? ReceiptId);
