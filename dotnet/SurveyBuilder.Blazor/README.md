# SurveyBuilder.Blazor (preview)

Register SurveyBuilder.Client and the host's token provider, then render:

```razor
@using SurveyBuilder.Blazor
<SurveyForm SurveyId="@surveyId" OnCompleted="@HandleReceipt" />
```

Use an interactive render mode; static SSR does not run JS Interop. Static web assets
include the pinned Form.io runtime, styles and adapter; npm/CDN is not required in the
consumer project. The component fetches only the published version and derives identity
from the host client's token. It supports loading, errors, retry, submission and disposal.

Blazor Server: register a token provider for the current user and application.
Blazor WebAssembly: use AddSurveyBffClient with the same-origin host/BFF transport described below.
Never place application client secrets in WebAssembly or browser configuration.
The package does not implement identity-provider login or token exchange.

## WebAssembly with same-origin BFF

The server host registers `AddSurveyClient`, its per-user token provider and
`AddSurveyBuilderMvc`, and maps controllers with cookie authentication and authorization.
This provides `/survey-response` (published survey), `/survey-response/csrf` and an
antiforgery-protected response POST. The central API still checks application/subject claims.
Do not enable credentialed cross-origin access to these endpoints.

In the WebAssembly client register only:

```csharp
builder.Services.AddSurveyBffClient(new Uri(builder.HostEnvironment.BaseAddress));
```

`SurveyForm` consumes `ISurveyRespondentClient`. On Server, `AddSurveyClient` resolves
it to the bearer client; on WebAssembly, `AddSurveyBffClient` resolves it to cookie +
antiforgery transport. Never register a central token provider in the WASM project.
The host must authenticate the user before opening the form. Expired login requires
host sign-in; mutations are not automatically retried. Use the same host/base path,
so the browser's same-origin cookie policy applies.
