# SurveyBuilder.Client (preview)

.NET 8 typed HTTP client for a **separately deployed central SurveyBuilder API**.
No EF Core, database access or application secret is included in this package.

```csharp
services.AddScoped<ISurveyAccessTokenProvider, YourTokenProvider>();
services.AddSurveyClient(new Uri("https://survey.example.com/"));
```

Implement `ISurveyAccessTokenProvider` using your identity provider. The current token
must include exactly one `application_id` GUID, the appropriate `permission` claim
(`survey.manage` or `survey.respond`) and, for responses, exactly one `sub` subject.
The application must be registered centrally. ApplicationCode is not authentication.
Do not use a shared service-account subject for individual user responses.

Use `SurveyClient` for lifecycle operations and `GetPublishedAsync` / `SubmitAsync`
for respondents. Mutations require the latest `Revision`. `SurveyApiException.StatusCode`
contains HTTP failures (400 validation, 401/403 authorization, 404 inaccessible resource,
409 conflict). Mutations have no automatic retries. Pass cancellation tokens.

Store tokens/secrets on the server. Cookie-based browser UIs need an authenticated,
antiforgery-protected host/BFF. Never embed client credentials in WebAssembly.
All APIs are preview contracts and may change before 1.0.
