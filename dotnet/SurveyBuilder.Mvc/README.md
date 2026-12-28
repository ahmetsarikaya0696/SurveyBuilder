# SurveyBuilder.Mvc

Razor survey designer, C# FluentValidation editor and reporting module for ASP.NET Core. The interactive editor uses the standard Blazor Server runtime.

Set `Survey:BaseAddress` to the central HTTPS API and `Survey:AuthenticationScheme` to the host's authentication scheme.
Call `services.AddSurveyIntegration(configuration)`, enable authentication/authorization/antiforgery and map controllers.
The default token provider reads the authenticated ticket's `access_token` and `expires_at`; the host must obtain and refresh a delegated central-API token.
For custom token acquisition or Blazor Server use `AddSurveyIntegration<YourTokenProvider>(configuration)` with a user-scoped `ISurveyAccessTokenProvider`.

Routes: `/survey-builder`, `/survey-platform`, `/survey-response` (cookie + antiforgery BFF).
Policies: `SurveyBuilderAdmin` requires `SurveyAdministrator`; `SurveyBuilderPlatform` requires `SurveyPlatformAdministrator`.
Central API permissions are independently enforced. Platform access must not be granted to normal application administrators.

The native HTML editor supports named steps, nested groups, choices, dates, numbers and attachments.
Use **Adım ekle** to define steps, then assign each top-level field or group to a step. Child fields follow their group.
**Önizle** validates the entire definition without saving and displays questions in respondent order.
The editor supports conditional visibility and required answers, bounded text patterns, ranges, and comparisons against earlier values.
Choose **Atamalar** to grant a user or organization access to a version. Register the optional Excel integration to show the definition import and export links.

Host layouts use `Survey:Ui:ThemeMode=Host` and `Survey:Ui:Layout` or its alias `LayoutPath`.
To configure a standalone MVC registration in code, use `services.AddSurveyBuilderMvc(ui => { ui.ThemeMode = SurveyThemeMode.Host; ui.LayoutPath = "~/Views/Shared/_Layout.cshtml"; })`.
When using `AddSurveyIntegration` or `AddSurveyModule`, configure `SurveyUiOptions` separately to avoid registering MVC twice.
The default standalone theme remains available for existing consumers. Optional CSS variables include `--sb-text`, `--sb-surface`, `--sb-border` and `--sb-accent`.

## Optional C# developer editor

The host must explicitly enable `Survey:Ui:EnableDeveloperEditor=true` for these routes. The default is disabled, even for developers.
Administrators edit declarative rules on the survey form. The C# editor uses a separate developer route and has no links in the management panel. Enabling the developer editor requires a trusted development workflow and a separately configured rule worker.
Open `/survey-builder/rules` and choose a survey version. Grant the host user the
`SurveyDeveloper` role and their central API token the application-scoped
`survey.rules` permission. Map `app.MapBlazorHub()` once in a classic MVC host.
Interactive Server Razor Components already map the hub.

Write a parameterless `SurveyValidator : AbstractValidator<Answers>`. The editor
highlights C#, completes schema field names, shows live Roslyn line and column
diagnostics, compiles drafts and tests example JSON. Publication freezes the
validator for that version. Install the SQL migration and validator worker on
the central Survey API host before saving or publishing rules.
