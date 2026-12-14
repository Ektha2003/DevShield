# Register an intent

In **Intents → Register intent**, choose a connected repository. The app uses the existing GitHub App installation with **Contents**, **Pull requests**, **Actions** and **Metadata** read access. The browser receives metadata and hashes. Installation credentials, file contents, workflow definitions and raw diffs remain server-side.

1. **Development requirement**. Choose an open PR to adopt its target branch, or start with the default branch and no PR. Issue number is optional. Explain the expected change and what must stay unchanged. Text provides context for reviewers. Only configured rules and supported executable assertions or trusted jobs verify behavior.
2. **Allowed change scope**. Select files or folders in the target branch. A folder creates a recursive `/**` pattern. GitHub's comparison shows suggestions, including old and new names for renames. They start unchecked. Review every selection. New files can also be named in **Advanced glob patterns**.
3. **Protection and verification**. Pick protected paths, contract operations and required jobs. Changing branches clears contract and test selections for review. Expand each selected pattern for matches in the available tree. A protected path wins even inside an allowed folder. Identical allowed and protected patterns are rejected. For partial overlap the preview identifies known conflicts, and IntentLock evaluates the actual PR independently, including both ends of a rename. Repository-level allowlists must also be satisfied.
4. **Review and save**. Confirm the repository, branch, PR, allowed paths, protections and jobs. Save a draft. Link a PR later from **Intents** or edit the draft to choose a live PR. If tracked revisions are stale, use **Pull requests → Sync from GitHub** before retrying.

Each edit or new link creates an immutable revision. Owners and reviewers approve the latest draft. Approval rechecks workspace access, PR eligibility, branch, base/head SHAs, selected operations and recipe identity. Draft or fork PRs cannot activate. An active revision remains in force while its replacement awaits review. Activating the replacement supersedes the prior approval and queues fresh combined analysis. Complete an active version before archiving. Drafts, completed and legacy cancelled versions can be archived. View previous configurations under **Review version**. The database records the actor, action, time, revision and approved version in the existing intent and audit records. Behaviour descriptions share the existing versioned JSONB definition. Archived is an additional integer enum value, so this change needs no schema migration.

## Verification boundaries

- Paths use case-sensitive repository-relative globs. `*` and `?` match within a segment. `**` occupies a full segment. Use up to 100 patterns for each list. The explorer shows regular files, including configuration filenames, never symlink targets. GitHub tree truncation or the 10,000-file cap produces a partial preview. Literal filenames containing wildcard characters are unavailable for exact checkbox selection.
- The picker checks up to ten scanner-recognized OpenAPI or Swagger named files with JSON, YAML or YML extensions. The supported format is OpenAPI 3.0. It lists up to 200 operations with document paths. Select all applies to the listed operations. Unsupported documents, unresolved references and missing baselines cannot establish compatibility. The existing artifact reader limits each regular UTF-8 file to 256 KiB and the read budget to 6 MiB. No application is executed to generate a specification.
- Choose an active workflow and inspect the exact baseline recipe on GitHub. SHA-256 covers the UTF-8 bytes including any BOM and original newlines. The server uses the same digest routine for discovery, activation and verification. A changed base recipe requires reselection. Job hints come from up to four eligible attempts among the latest 30 runs with the same recipe. Discovery reads up to 100 jobs and 100 artifact records per examined run. Only supported artifact prefixes with an attempt suffix are listed. See [pipeline documentation](pull-request-pipeline.md) for result validation.
- A historical run or job name only suggests configuration. Verification requires the reviewed recipe at base and head, exact repository, workflow ID, path, PR head SHA, supported event, completed attempt, unambiguous job and hosted runner. Required artifacts must pass the existing archive and provenance checks. Missing or ambiguous proof stays **Not verified**. No selected job means **Not configured**. This is separate from the overall policy verdict. A successful job does not independently prove what its steps tested. Review checkout behavior, dependencies and commands before approval.
- IntentLock findings, CodeRipple impacts and incomplete coverage are separate in the combined report. A failed GitHub check only prevents merging when GitHub enforces it as a required check. No branch protection settings are changed.

## Authorized API

All discovery paths are GET requests relative to `/api/v1/repositories/{id}/intent-discovery` with the authenticated workspace's `workspaceId`. The server resolves installation and repository identifiers from the connected repository and checks authorization again after each read.

| Path | Input beyond workspace | Result |
| --- | --- | --- |
| `/options` | None | Repository name, default, up to 500 branches, open PR metadata, up to 300 workflows and limitations. A PR inventory over 500 fails closed. |
| `/tree` | `branch` | Pinned commit, file paths, supported operations and limitations |
| `/changes` | `number` | Base and head, up to 300 compared files including previous paths, coverage |
| `/workflow` | `branch`, `workflowId` | Baseline commit, hash, job names, optional artifact prefixes and sample run ID |

The existing write endpoint accepts either a local `pullRequestId` or a verified GitHub `pullRequestNumber`. Both can be absent on a new draft. The archive action is `POST /api/v1/intents/{id}/archive?workspaceId=…` with the existing same-origin CSRF header. [Intent API and selector reference](intent-lock.md)

## SmartStock example

On 14 December 2026 the read-only inspection of [SmartStock at the observed revision](https://github.com/Ektha2003/SmartStock/tree/e9173c055fc0f5c5c1ef9e6c6dbed599d3a7d3e0) returned one branch, 212 files and C#, JavaScript, Python, HTML and CSS language entries. No open pull requests, Actions workflows or supported OpenAPI operations were returned. The [live wizard test](../codex-evidence/04-test/intent-registration.md#live-draft-registration) saved this example in local DevShield as an unlinked draft. It remains inactive.

```json
{
  "title": "Clarify dashboard loading feedback",
  "description": "Clarify the progress message while the dashboard loads.",
  "targetBranch": "main",
  "definition": {
    "expectedBehaviour": "Users can tell when dashboard data is still loading.",
    "preserveBehaviour": "Keep authentication and dashboard data retrieval unchanged.",
    "allowedPaths": ["frontend/src/pages/dashboard/DashboardPage.jsx"],
    "protectedPaths": [
      "backend/src/SmartStock.API/Controllers/AuthController.cs",
      "backend/src/SmartStock.API/Controllers/DashboardController.cs",
      "backend/src/SmartStock.Infrastructure/Services/DashboardService.cs"
    ],
    "protectedContracts": [],
    "requiredTests": []
  }
}
```

File rules can detect changes to these paths. The loading experience still needs a UI test or human review.
