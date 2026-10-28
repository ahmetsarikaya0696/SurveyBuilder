# SurveyBuilder.Mvc (preview)

Add the central client and host token provider, then call `services.AddSurveyBuilderMvc()`.
Enable static files, authentication, authorization and `app.MapControllers()` in the host.
The compiled management views are served under `/survey-builder`.

The default `SurveyBuilderAdmin` policy requires the authenticated `SurveyAdministrator` role.
Replace this named policy after registration if your host uses another authorization rule.
Cookie mutations require antiforgery. The central API token stays in the server-side token provider;
no identity-provider secrets are sent to the browser. Use a per-user management token.

Form.io 5.7.0 and adapter JS/CSS are included as static web assets. Consumers do not need npm,
Python, Node.js, a CDN, or manual asset copying. Building and packing from source
also requires only the .NET SDK: `dotnet msbuild dotnet/Survey.Pack.proj`. Original MIT notice is included in the nupkg.

The supported question editor is Turkish and limited to the central schema contract.
Keyboard controls add/open questions without dragging. Renderer errors are associated
with labeled inputs. Chromium exercises keyboard and mobile scenarios; this is not a
claim of complete WCAG certification for every host theme or upstream component.

The read-only central console is at `/survey-platform`. Its separate
`SurveyBuilderPlatform` policy requires `SurveyPlatformAdministrator`; its server token
must have `survey.platform`. It provides paged application/survey selection, versions and
response reports. Never give this token to a normal application administrator.
