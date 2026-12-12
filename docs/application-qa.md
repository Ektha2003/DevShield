# Workspace workflow review

Reviewed 12 December 2026 on Windows against the React application, the .NET API and an isolated PostgreSQL 18 test cluster.

| Workflow | Repair or check | Evidence |
| --- | --- | --- |
| Sign-in and workspace selection | Successful OAuth returns to the application. Installation setup and GitHub Check links open the appropriate workspace. Concurrent requests in one tab share session refresh. | Database-backed callback tests, API client tests and a browser report deep-link test |
| GitHub repositories and pull requests | Installation controls respect the workspace role and skip suspended installations. The import uses GitHub pagination links. Repository selectors and PR lists follow API pagination. | Importing twice produced one supported PR. Tests also exercised a different workspace, draft PRs and fork PRs. |
| Intent registration | The form submits the issue or PR link, restores a preselected repository after options load and uses the repository or PR target branch. Edits retain existing configuration and server refetches preserve unsaved input. | Form validation tests and browser cases for a linked draft and a repository whose default branch is `develop` |
| Protection rules | Configuration rules can specify a JSON pointer. Empty workspaces offer a repository connection path. The editor resets when the selected repository changes. | Browser cases for creating a configuration rule and opening the rules page in an empty workspace |
| Scan inventory | Active scans poll. File and endpoint pages stay tied to one scan while paging. A loading or failed request has an explicit state. | Browser case for independently loading scan history and paginated inventory |
| Analysis reports | History is newest first with a stable cursor. Reports distinguish unavailable verification and failed requests from empty findings. Retry opens the new run. | PostgreSQL-backed history checks and a browser scenario for retrying a failed analysis |
| Dependency graph and layout | Graph search runs before the rendering limit. The impact filter includes intermediate nodes. Node and edge labels use theme colors. | Browser cases for graph filtering, light and dark text, navigation, and centered loading on desktop and mobile |

## Rechecking a missing PR locally

Sign in as a workspace owner, open **Pull requests**, select the connected repository and use its sync action. A supported open PR can be imported even if the original webhook was missed. The current import intentionally excludes draft and fork PRs. If a supported PR still does not appear, check that the GitHub App installation has access to that repository, then inspect the sync response and the delivery status in GitHub. A passing fixture does not establish delivery for a particular account.

## Verification limits

The browser tests simulate authenticated API responses and unavailable SignalR. The backend integration tests use real PostgreSQL and a controlled GitHub gateway. The live smoke checks reached local HTTPS and exercised anonymous access. Live GitHub consent, installation, delivery of the user's PR, authenticated WebSockets and production Docker/Nginx routing were not verified in this pass. See the [test evidence](../codex-evidence/04-test/application-review.md) for exact commands and results.
