# GitHub App setup and verification

DevShield uses GitHub OAuth for sign-in and a GitHub App for installation tokens, repository access and webhooks. The runtime configuration keeps the OAuth Client ID/secret separate from the numeric App ID and RSA private key. They may come from the GitHub App's OAuth settings or from a separately registered OAuth App. Use a private test App and disposable repository for the first integration run.

## Register the App

1. In GitHub, open **Settings → Developer settings → GitHub Apps → New GitHub App**. For an organization-owned App, use that organization's developer settings.
2. Set the homepage URL to the DevShield HTTPS origin, such as `https://devshield.example.com`.
3. Under **Identifying and authorizing users**, set **Callback URL** to `https://devshield.example.com/api/v1/auth/github/callback`. If using a standalone OAuth App for sign-in, set the same callback URL on that OAuth App. Keep user authorization during GitHub App installation disabled so GitHub uses the separate setup URL. Keep expiring user access tokens enabled. The server uses the OAuth token immediately and does not persist it.
4. Under **Post installation**, set **Setup URL** to `https://devshield.example.com/api/v1/github/setup`. Start installation via DevShield so GitHub can return the browser-bound state value. Leave redirect-on-update disabled. Existing installation repository changes arrive via webhooks.
5. Under **Webhook**, enable **Active**, set **Webhook URL** to `https://devshield.example.com/api/webhooks/github`, and set a randomly generated webhook secret. Keep SSL verification enabled.
6. Set repository permissions to **Metadata: Read-only**, **Contents: Read-only**, **Pull requests: Read-only**, and **Actions: Read-only**. Contents allows the scanner to read pinned Git objects. If organization installations are needed, also grant **Members: Read-only** at organization level. DevShield checks the active organization admin role before binding an organizational installation. Grant **Checks: Read and write** to publish unified PR analysis and accept the updated permissions on existing installations.
7. Subscribe to **Pull request** and **Workflow run** events. GitHub App lifecycle events supply installation and installation-repository changes. Save the App and record its numeric App ID, URL slug and Client ID.
8. Generate an OAuth client secret and then a private key under **Private keys**. Save them in server-only secret configuration. In GitHub, install on **Only select repositories** during testing.

[Registering a GitHub App](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/registering-a-github-app) · [GitHub App permissions](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/choosing-permissions-for-a-github-app) · [GitHub App OAuth and PKCE](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-user-access-token-for-a-github-app) · [Installation state](https://docs.github.com/en/apps/sharing-github-apps/sharing-your-github-app)

## Server settings

Use environment variables or map double underscores to colons for .NET development user secrets. Set all URLs to the same HTTPS origin. Avoid putting secrets in command history, shell output, frontend settings, or checked-in files.

| Environment variable | Value |
| --- | --- |
| `GitHub__PublicOrigin` | Exact HTTPS origin, without an application path |
| `GitHub__AppClientId` | Client ID from the GitHub App's General settings for discovering existing installations |
| `GitHub__AppClientSecret` | Client secret generated for that same GitHub App, stored server-side |
| `PublicAppUrl` | Optional HTTPS frontend origin for Check details links. Defaults to `GitHub__PublicOrigin`. |
| `GitHub__AppId` | Numeric GitHub App ID |
| `GitHub__AppSlug` | URL slug after `github.com/apps/` |
| `GitHub__ClientId`, `GitHub__ClientSecret` | GitHub App OAuth client credentials |
| `GitHub__PrivateKeyPath` | Path to the server-readable RSA private PEM file. Mount it read-only when using containers. |
| `GitHub__PrivateKey` | PEM content alternative to the file path. Multiline or literal newline escapes are supported. Local Compose passes this variable to the API. |
| `GitHub__WebhookSecret` | Same high-entropy value as the GitHub App webhook secret |
| `Auth__SigningKey` | Separate random signing key of at least 32 bytes |
| `Auth__Issuer`, `Auth__Audience` | Defaults are `DevShield` and `DevShield.Api` |
| `ConnectionStrings__DevShield` | Application PostgreSQL connection |
| `Hangfire__Enabled`, `ConnectionStrings__Hangfire` | Set enabled to `true` and provide PostgreSQL storage to process the inbox |
| `ForwardedHeaders__KnownProxies__0` | Exact trusted reverse proxy IP. Add one indexed value per proxy; do not trust arbitrary forwarded headers. |

For this implementation, `PUBLIC_BASE_URL` is not read directly. Map it to `GitHub__PublicOrigin`; map `GitHubOAuth__ClientId` and `GitHubOAuth__ClientSecret` to `GitHub__ClientId` and `GitHub__ClientSecret`; map `Jwt__Secret`, `Jwt__Issuer` and `Jwt__Audience` to `Auth__SigningKey`, `Auth__Issuer` and `Auth__Audience`; and map `ConnectionStrings__DefaultConnection` to `ConnectionStrings__DevShield`. The session cookies and bearer-token validation both use `Auth:SigningKey`; there is no separate `Jwt:Secret` setting in the current implementation. The GitHub App JWT `iss` claim is the numeric `GitHub:AppId`, while OAuth's `client_id` remains the GitHub App OAuth Client ID.

For native Windows development, the HTTPS endpoints are `https://localhost:5173` (Vite/browser) and `https://localhost:7235` (ASP.NET Core). Run `powershell -ExecutionPolicy Bypass -File frontend/scripts/setup-local-https.ps1`, then set local User Secrets to `GitHub:PublicOrigin=https://localhost:5173`. In the GitHub App settings, use homepage `https://localhost:5173`, callback URL `https://localhost:5173/api/v1/auth/github/callback`, and setup URL `https://localhost:5173/api/v1/github/setup`. The development webhook URL must be public HTTPS; for the existing API tunnel use `https://0jc0rq3g-7235.inc1.devtunnels.ms/api/webhooks/github`. The webhook endpoint is `/api/webhooks/github` and verifies the raw request body using `GitHub:WebhookSecret`.

Apply migrations before the API starts. Expose the API and browser UI under the same HTTPS domain. The browser endpoints rely on Secure cookies and do not grant cross-origin CORS access. The API processes `X-Forwarded-For` and `X-Forwarded-Proto` only from loopback or explicitly configured `ForwardedHeaders:KnownProxies`; set the exact Nginx container IP in production and keep upstream ports private. At each ingress proxy, suppress logging of callback/setup query strings and keep authorization and cookie headers out of logs. For public webhooks, verify the reverse proxy forwards the original body and GitHub headers.

## API reference

All authentication and repository endpoints are under `/api/v1`. The GitHub webhook route is `POST /api/webhooks/github`.

| Request | Inputs and result |
| --- | --- |
| `GET /auth/github` | Start a browser navigation to GitHub with S256 PKCE. |
| `GET /auth/github/callback` | GitHub supplies code and state. A valid login creates or loads the user and personal workspace, then redirects home with session cookies. A second authorization can complete installation binding. |
| `GET /auth/me` | Current user and workspace memberships. |
| `POST /auth/refresh`, `POST /auth/logout` | Same-origin requests with `X-DevShield-CSRF: 1`. Refresh rotates within a 14-day session family. Logout or reuse revokes the family and invalidates JWT-backed access. |
| `GET /github/install-url?workspaceId=...` | Owner only. Include `X-DevShield-CSRF: 1`. Navigate the browser to the returned URL. Same-origin browser GETs may use Fetch Metadata in place of an Origin header. |
| `GET /github/setup` | GitHub returns installation ID and state. DevShield initiates fresh GitHub OAuth to verify the same actor before binding. |
| `GET /github/installations?workspaceId=...` | Owner-only installation inventory. |
| `GET /github/installations/{id}/repositories?workspaceId=...` | Owner-only listing of repositories GitHub grants to this active installation. The route ID is DevShield's internal UUID. |
| `POST /repositories` | Owner only. JSON includes `workspaceId`, `installationId` and numeric `gitHubRepositoryId`. Include the CSRF header. |
| `GET /repositories?workspaceId=...` | Connected repositories visible to the caller, with optional cursor and page size. |
| `GET /repositories/{id}?workspaceId=...` | Read a visible connected repository. |
| `DELETE /repositories/{id}?workspaceId=...` | Owner-only disconnect. Keeps the historical identity and disables catalog access. |
| `POST /repositories/{id}/sync?workspaceId=...` | Owner-only refresh of the repository's installation inventory. Include the CSRF header. Removed repositories remain disconnected until explicitly reconnected. |
| `POST /api/webhooks/github` | Validate raw-body HMAC, deduplicate delivery IDs and persist normalized work. Unbound installations and unsupported events are acknowledged without queueing. |

Access cookies last five minutes. The refresh cookie is HttpOnly, Secure and SameSite Strict. Serialize browser refresh requests so a legitimate parallel request cannot look like token reuse. Use a same-origin client with cookies and serialize refresh attempts across tabs. For browser testing, use the built-in console only to send same-origin API requests. Do not inspect or copy cookie values.

## Live verification procedure

1. Use an authorized HTTPS test origin, apply migrations and start the API with Hangfire enabled. Navigate to `/api/v1/auth/github` in the browser. Verify GitHub consent and confirm `/api/v1/auth/me` returns one personal workspace. Sign in again and verify it reuses the workspace.
2. From the same-origin browser, request the installation URL with the workspace UUID and CSRF header. Follow the returned URL, select the test repository, and complete the follow-up OAuth authorization. Confirm one installation is bound and that the list contains only repositories selected in GitHub.
3. Connect the repository, verify its detail and list views, then open and push to a same-repository PR. In the App's **Advanced → Recent deliveries**, locate the signed pull request request and its successful acknowledgement. Verify the worker creates a queued analysis run for the current head and reuses the logical run on redelivery.
4. Run an existing scoped GitHub-hosted workflow on the test repo and check that the completion webhook yields a workflow observation. Workflow observations prompt the unified pipeline to retrieve eligible exact-head results from GitHub. Configure the workflow selector in the approved intent or repository rules.
5. Remove the test repository from the installation or uninstall the test App from that account. Verify access is revoked, then redeliver the event and verify that the state remains unchanged. Test logout and verify a subsequent request to `/auth/me` returns 401.
6. Save actual delivery IDs, HTTP statuses and redacted logs in the competition evidence. Keep OAuth codes, GitHub tokens, app keys and session cookies out of evidence.

The recurrent Hangfire inbox job runs once per minute and retries provider failures with backoff. Intake applies cheap revocations immediately when the installation lock is available, otherwise the worker reconciles them. PR jobs create durable queued inputs for the [unified pipeline](pull-request-pipeline.md). Live GitHub testing requires a registered App, credentials and an HTTPS endpoint reachable by GitHub.

## Link an existing installation

When Vite proxies an API tunnel, keep the callback and Setup URL on the HTTPS frontend. Point the GitHub webhook to the public tunnel at `/api/webhooks/github`. For local development set `DEV_API_PROXY_TARGET` to the tunnel origin in `frontend/.env.local`. Vite sends the upstream Host header and uses Microsoft's documented header for API navigations through an HTTPS Dev Tunnel. [Dev Tunnels web forwarding](https://learn.microsoft.com/en-us/azure/developer/dev-tunnels/security#anti-phishing-protection)

1. In **GitHub Apps → DevShield → General**, register the same HTTPS callback used for sign-in under **Identifying and authorizing users**. For local Vite development this is `https://localhost:5173/api/v1/auth/github/callback`. Keep the post-installation Setup URL at `https://localhost:5173/api/v1/github/setup`.
2. Set `GitHub__AppClientId` and `GitHub__AppClientSecret` on the backend, then restart it. When using .NET User Secrets the keys are `GitHub:AppClientId` and `GitHub:AppClientSecret`. These values belong to the GitHub App even when a separate OAuth App handles sign-in.
3. In DevShield, open **Repositories → Link an existing installation** and authorize with the GitHub account used for sign-in. Choose the account whose installation you administer. DevShield holds the short-lived selection in server memory for five minutes and verifies ownership and administrative authority again at binding. GitHub documents the token and installation permissions in its [installation API reference](https://docs.github.com/en/rest/apps/installations#list-app-installations-accessible-to-the-user-access-token).
4. Connect a repository. A successful new connection or reconnection queues an open-PR import in the existing delivery inbox. Enable the Hangfire worker to process it automatically. Owners and reviewers with repository access can also use **Pull requests → Sync from GitHub**. Drafts and fork PRs are excluded.

### GitHub rejected the GitHub App credentials

The callback can arrive successfully while the server-side exchange of the authorization code fails. GitHub returns [`incorrect_client_credentials`](https://docs.github.com/en/apps/oauth-apps/maintaining-oauth-apps/troubleshooting-oauth-app-access-token-request-errors) when it rejects the client ID and secret pair. DevShield sends browsers to `/auth/error?reason=app-client` for this failure during linking. The workspace owner check has already passed. Installation administration is checked later, when you choose an installation.

1. Open **GitHub → Settings → Developer settings → GitHub Apps → your app → Credentials**. Confirm that the client ID matches `GitHub:AppClientId`. Generate a new **client secret** for that GitHub App. Leave the sign-in OAuth App, PEM, webhook secret and callback URL unchanged.
2. From the repository root in PowerShell, run `.\tools\set-github-app-secret.ps1` and paste the full secret into the hidden prompt. Alternatively, open **DevShield.API → Manage User Secrets** in Visual Studio and replace only `GitHub:AppClientSecret`. Use .NET User Secrets for local development only. If the API process has `GitHub__AppClientSecret` set, update that override too.
3. Restart the API. Start a fresh **Link an existing installation** request from Repositories with the same GitHub account. A successful callback leads to the installation selector. Select and link the account, then confirm its authorized repositories appear. Retire any replaced client secret once other users of it have migrated.

For an expired request, start again in the same browser. For a mismatched account, authorize with your DevShield sign-in account. Avoid copying callback URLs, codes, cookies or secrets into reports. An empty installation list after authorization is a separate issue. Verify the app is installed on an account you can access and the installation is active.
