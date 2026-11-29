# SurveyBuilder.Mvc

Razor survey designer, C# FluentValidation editor and reporting module for ASP.NET Core. The interactive editor uses the standard Blazor Server runtime.

Set `Survey:BaseAddress` to the central HTTPS API and `Survey:AuthenticationScheme` to the host's authentication scheme.
Call `services.AddSurveyIntegration(configuration)`, enable authentication/authorization/antiforgery and map controllers.
The default token provider reads the authenticated ticket's `access_token` and `expires_at`; the host must obtain and refresh a delegated central-API token.
For custom token acquisition or Blazor Server use `AddSurveyIntegration<YourTokenProvider>(configuration)` with a user-scoped `ISurveyAccessTokenProvider`.

Routes: `/survey-builder`, `/survey-platform`, `/survey-response` (cookie + antiforgery BFF).
Policies: `SurveyBuilderAdmin` requires `SurveyAdministrator`; `SurveyBuilderPlatform` requires `SurveyPlatformAdministrator`.
Central API permissions are independently enforced. Platform access must not be granted to normal application administrators.

The HTML editor supports questions, options, containers, conditional fields, templates, ordering and lifecycle actions through native form posts.
Preview is read-only; conditional visibility is exercised by the native Blazor respondent component.

## Validation editor

Open `/survey-builder/rules` and choose a survey version. Grant the host user the
`SurveyDeveloper` role and their central API token the application-scoped
`survey.rules` permission. Map `app.MapBlazorHub()` once in a classic MVC host.
Interactive Server Razor Components already map the hub.

Write a parameterless `SurveyValidator : AbstractValidator<Answers>`. The editor
highlights C#, completes schema field names, shows live Roslyn line and column
diagnostics, compiles drafts and tests example JSON. Publication freezes the
validator for that version. Install the SQL migration and validator worker on
the central Survey API host before saving or publishing rules.
