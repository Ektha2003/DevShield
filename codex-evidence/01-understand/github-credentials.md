# GitHub credential configuration root cause — 10 December 2026

Prompt excerpt: “When clicking Login with GitHub, the application returns 503… Begin by inspecting the existing implementation and fixing the 503 authentication error.” The prompt contained secret values; none are reproduced here.

Inspection read `AGENTS.md`, `GitHubAuthRoutes.cs`, `GitHubGateway.cs`, `ApiFoundation.cs`, `Program.cs`, `appsettings.Development.json`, `launchSettings.json`, Vite config, User Secrets metadata and the GitHub integration tests.

## Findings

- `GET /api/v1/auth/github` returns the observed 503 when `GitHub:PublicOrigin` is absent/invalid or `Auth:SigningKey` is shorter than 32 bytes. The required origin must be an HTTPS origin.
- The supplied `PUBLIC_BASE_URL` key is not read by the existing application. The User Secrets file already had `Auth:SigningKey` (64 characters) and `ConnectionStrings:DevShield`; `GitHub:PublicOrigin` was absent. The supplied HTTP origin would still fail the code’s HTTPS validation.
- The existing application keys are `GitHub:PublicOrigin`, `GitHub:ClientId`, `GitHub:ClientSecret`, `GitHub:AppId`, `GitHub:AppSlug`, `GitHub:PrivateKeyPath` (or `GitHub:PrivateKey`), `GitHub:WebhookSecret`, `Auth:SigningKey`, `Auth:Issuer`, `Auth:Audience`, and `ConnectionStrings:DevShield`. Hangfire additionally needs `Hangfire:Enabled` and `ConnectionStrings:Hangfire`.
- `Auth:SigningKey` is the HMAC key both used to sign session access JWTs and used by JWT validation. There is no distinct `Jwt:Secret` or `SessionSigningKey` in the source. The GitHub App's RSA private key signs App JWTs and is a separate credential. The App JWT issuer must be numeric `GitHub:AppId`, not the OAuth Client ID; source inspection found and fixed that defect.
- `GitHub:ClientId`/`ClientSecret` are used only for the user OAuth exchange. They can be supplied by the GitHub App's OAuth settings or a separate OAuth App. The App ID/private key are used for App JWTs and installation operations.

## Decisions

Map the user-provided configuration names into the existing keys rather than create a parallel configuration model. Set `GitHub:PublicOrigin` to `https://localhost:5173`, keep the browser and callback on that same origin for host-only Secure cookies, use the already configured database connection, and keep credentials in local .NET User Secrets. Export the trusted Windows localhost development certificate outside the repository. Do not disable TLS validation.

The supplied secrets were written only to local User Secrets for the requested integration work. Because secret values appeared in the prompt, rotate OAuth client secret, webhook secret and JWT signing key before treating them as production credentials. Model/reasoning selections require manual confirmation.
