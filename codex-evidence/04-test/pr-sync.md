# Pull request recovery

2026-12-11. User report “I rais an pr in github but it not get”. Inspected the database list and webhook projection. No evidence of the specific live delivery was available.

After restarting the API, select a connected repository in Pull requests and click Sync from GitHub as owner. POST /api/v1/repositories/{id}/pull-requests/sync?workspaceId={workspaceId} uses the installation with read permissions and queues supported open same-repository PRs through the existing pipeline. Drafts and forks are excluded. Ten full pages of 50 abort the import. Missing rows do not imply closure. Closure updates still require webhooks. The UI polls local records every 30 seconds and shows the first page. Automatic processing requires webhook delivery and Hangfire.

Edited GitHubIntegrationRoutes, GitHubGateway, GitHubWebhookProcessor, App.tsx and api.ts. Added coverage in GitHubGatewayTests and landing.spec.ts.

- dotnet test tests/IntegrationTests -c Release --no-restore --filter FullyQualifiedName~GitHubGatewayTests passed 2 tests.
- npm --prefix frontend run test passed 12 tests.
- npm --prefix frontend run test:e2e -- -g "missed pull" passed one browser test with mocked API and intentionally blocked SignalR.
- npm --prefix frontend run lint and npm --prefix frontend run build passed with a bundler directive warning.

Live GitHub, database projection and human verification pending. GPT-6.2-astra, reasoning effort requires manual confirmation.
