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
Blazor WebAssembly: only use a suitably scoped user token or a host/BFF transport.
Never place application client secrets in WebAssembly or browser configuration.
The package does not implement identity-provider login or token exchange.
