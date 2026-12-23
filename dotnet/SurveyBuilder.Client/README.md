# SurveyBuilder.Client

Central Survey API HTTP/DTO client and same-origin browser BFF transport. No database, Python or Node.js dependency.

Server: `AddSurveyClient(centralApiUri)` plus a per-user `ISurveyAccessTokenProvider`.
MVC hosts can use `SurveyBuilder.Mvc`'s configuration-based `AddSurveyIntegration` instead.
WebAssembly: `AddSurveyBffClient(hostBaseUri)`; never register a secret or central token in the browser.

Application and subject identity come from the validated central JWT, not request fields.
Mutations are not automatically retried. SurveyAnswers and the shared C# schema validator
support native Razor/Blazor rendering, including trimmed WASM.

If the host cannot refresh an expired session, its token provider can throw
`SurveySessionException`. The MVC module returns HTTP 401 and preserves the
submitted text on the draft and rule editor pages.

## Response drafts • 0.4.0-preview.2

SurveyClient and SurveyBffClient implement ISurveyDraftClient. Call GetProgressAsync after GetPublishedAsync. SaveStepAsync takes a SaveSurveyStep containing the complete answer snapshot, zero-based step, page size (1–200) and expected revision (null only for creation). Persist the returned revision in the form state. NextKey identifies the first visible top-level component on the next page. On the last page it points to that page. Use SubmitDraftAsync with the latest revision. A stale write returns 409. Reload explicitly and never replay a failed mutation automatically. Subject and application come only from server authentication.
