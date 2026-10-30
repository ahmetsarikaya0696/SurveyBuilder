# SurveyBuilder.Mvc

Native Razor survey editor and reporting module. No Form.io, JavaScript, Python, Node.js or asset copying.

Set `Survey:BaseAddress` to the central HTTPS API and `Survey:AuthenticationScheme` to the host's authentication scheme.
Call `services.AddSurveyIntegration(configuration)`, enable authentication/authorization/antiforgery and map controllers.
The default token provider reads the authenticated ticket's `access_token` and `expires_at`; the host must obtain and refresh a delegated central-API token.
For custom token acquisition or Blazor Server use `AddSurveyIntegration<YourTokenProvider>(configuration)` with a user-scoped `ISurveyAccessTokenProvider`.

Routes: `/survey-builder`, `/survey-platform`, `/survey-response` (cookie + antiforgery BFF).
Policies: `SurveyBuilderAdmin` requires `SurveyAdministrator`; `SurveyBuilderPlatform` requires `SurveyPlatformAdministrator`.
Central API permissions are independently enforced. Platform access must not be granted to normal application administrators.

The HTML editor supports questions, options, containers, conditional fields, templates, ordering and lifecycle actions through native form posts.
Preview is read-only; conditional visibility is exercised by the native Blazor respondent component.
