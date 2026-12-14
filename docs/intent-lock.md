# IntentLock

IntentLock checks an immutable approved development intent and the repository's configured protection rules against a pinned pull request. Changes in scope, confirmed policy violations, potential impact and incomplete verification produce distinct outcomes. The engine performs deterministic checks and never runs repository code.

## Intent and approval

Use the [four-step registration guide](intent-registration.md) for GitHub discovery, baseline hashing, limits and a SmartStock draft. Members with repository access can save a draft without an issue or pull request. Linking or editing creates a new version. An approved version stays in force until a reviewer activates its replacement, completes it or explicitly cancels it. A reviewer or owner can activate the latest draft only after live confirmation of its open same-repository PR, target branch, pinned revisions and relevant baseline files. Completed and archived versions are read-only. The audit log retains status transitions and approval identity.

Example request body for a checkout discount change:

```json
{
  "title": "Fix checkout discount",
  "description": "Correct percentage discount calculation",
  "targetBranch": "main",
  "issueNumber": 42,
  "definition": {
    "allowedPaths": ["src/Services/DiscountService.cs", "tests/DiscountServiceTests.cs"],
    "protectedPaths": ["src/Services/PaymentService.cs", "src/Authorization/**"],
    "protectedContracts": [
      { "type": "ProtectedApiContract", "path": "docs/openapi.json", "selector": "/api/orders/checkout", "method": "POST" }
    ],
    "severity": { "scopeViolation": "High", "contractViolation": "Critical", "regressionFailure": "Critical" }
  }
}
```

The wizard computes the recipe digest from the target branch. Each `requiredTests` entry must identify a GitHub `workflowId`, canonical `workflowPath`, exact `recipeSha256`, and job display name `job`. A test suite name alone cannot establish workflow provenance. Review the exact recipe before approval.

## Rule reference

Repository rules accept `{ "title": "...", "rule": { ... } }`. Severity is independent of confidence.

| Type | Rule parameters and behavior |
| --- | --- |
| AllowedPath | `path` is a repository-relative glob. Repository allowlist entries form a union. If both repository and approved-intent allowlists are present, a file must satisfy both. |
| ProtectedPath | `path` is a glob. Every matching add, modification, removal or rename endpoint is confirmed against the pinned file list. |
| ProtectedMethodSignature | `path` is a C# file and `selector` is `Namespace.Type::Method`. Roslyn compares the source signature set for the selected overloads. It tracks modifiers, return type, parameters, and generic constraints. Changes in imports with identical declaration syntax are potential impact. |
| ProtectedApiContract | `path` is checked-in OpenAPI 3.0 JSON or YAML, `method` is the uppercase HTTP method and `selector` the exact route. Compares the selected operation, inherited path parameters and document security. Bounded internal references are included. External references, alias expansion and cycles produce incomplete verification. |
| RequiredRegressionTest | `test` selects an exact reviewed recipe and job. Only verified success passes and verified failure is confirmed. Missing, skipped, ambiguous or unverifiable evidence remains unknown. |
| ProtectedConfiguration | `path` is a nonsensitive JSON file and `selector` is a JSON Pointer. Compares the selected canonical value or reports its verified removal. A missing baseline is incomplete. |
| BehaviourAssertion | `assertion` can be `json-equals` with a JSON pointer and scalar `expected`, `openapi-operation` with a method and route, or `test` with a verified workflow mapping. `description` is explanatory metadata. It never becomes executable logic. |

Path matching is case-sensitive. `*` matches within a segment, `?` matches one character within a segment, and `**` matches zero or more directory levels when it occupies an entire segment. Both ends of a rename participate in scope and protection checks. Ambiguous paths are incomplete evidence. Rules comparing artifact contents are path-bound.

The workflow gate verifies the configured recipe hash at the target base and head, workflow ID/path, same-repository exact-head `push` or `workflow_dispatch` run, attempt, completion, exact job name and GitHub-hosted runner metadata. Configure the approved recipe to check out the exact event SHA and run its intended tests on GitHub-hosted infrastructure. Workflow observations alone cannot verify a result. Reusable workflows, mutable dependencies, different checkout targets and unsupported runner metadata require separate review. Byte-level recipe SHA-256 is calculated from the checked-in UTF-8 file. [Workflow runs](https://docs.github.com/en/rest/actions/workflow-runs) · [Workflow jobs](https://docs.github.com/en/rest/actions/workflow-jobs)

## APIs

All routes are under `/api/v1` and take `?workspaceId=<uuid>`. Use same-origin authenticated requests and the `X-DevShield-CSRF: 1` header for changes.

| Method and route | Action |
| --- | --- |
| GET `/repositories/{id}/pull-requests` | Open PR IDs projected from webhooks, sync or reviewed GitHub number selection. Optional `before` PR number and `pageSize`. |
| GET, POST `/repositories/{id}/intents` | List revisions or create a draft. List supports UUID `cursor` and `pageSize`. |
| GET, PUT, DELETE `/intents/{id}` | Read a revision, create a new revision, or cancel a draft/active revision. |
| POST `/intents/{id}/activate`, `/complete`, `/archive` | Approve, complete or archive an eligible intent. |
| POST `/intents/{id}/link-pull-request` | Create a linked draft version. Body `{ "pullRequestId": "<internal UUID>" }`. |
| GET, POST `/repositories/{id}/protection-rules` | Read current rules or create a new rule. |
| PUT, DELETE `/protection-rules/{id}` | Replace a current rule revision or remove it from future policy versions. |
| GET, POST `/pull-requests/{id}/intent-overrides` | Read exception history or create a reviewed exception. Body fields are `ruleId`, `headSha`, `reason`, and optional exact `path`. |
| DELETE `/pull-requests/{id}/intent-overrides/{overrideId}` | Revoke an exception and queue reevaluation. |
| POST `/pull-requests/{id}/analyse-intent` | Queue analysis and return the run location. A matching in-flight analysis is reused. |
| GET `/intent-runs/{id}`, `/intent-runs/{id}/findings` | Read status, verdict, pinned revisions and filtered repository-scoped finding evidence. Findings support `cursor` and `pageSize`. |

Reviewers and Owners can manage repository rules and overrides with repository access. Overrides apply only to the exact PR head, approved intent revision and policy version. The original finding stays visible as `Overridden`. Missing evidence cannot be waived. The database records grant/revocation actions with reason, actor, rule and scope.

## Analysis and limits

PR and workflow webhooks use the shared `AnalysisRun` pipeline. Hangfire processes pending IntentLock runs. GitHub files are retrieved from the immutable comparison, with up to 300 paths and bounded patches. When GitHub's inventory reaches a cap or disagrees with the PR metadata, known findings are retained and coverage is incomplete. Content checks read regular Git blobs at the merge base and head (test recipes at target base and head). File text and patches are discarded after analysis. Findings persist rule IDs, provenance, category, confidence, severity, path and available line, commit IDs, explanation, evidence and remediation.

The run verdict is `Blocked` for any unoverridden confirmed violation, `Incomplete` for unresolved evidence, `Review` for unoverridden potential impact and `Passed` when the supported checks complete cleanly. Closed, draft and fork PRs are excluded. Send another PR webhook if an older local PR was projected before target branch capture was added. The [combined pipeline](pull-request-pipeline.md) publishes GitHub checks. The internal Blocked verdict means a policy violation. Merge enforcement depends on GitHub required-check settings.

[GitHub commit comparison limits](https://docs.github.com/en/rest/commits/commits#compare-two-commits) · [GitHub App setup](github-app-setup.md)
