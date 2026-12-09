# CodeRipple impact analysis

CodeRipple queues an advisory report for an open, same-repository GitHub pull request. It pins the target base and head, resolves the merge base using GitHub's immutable comparison, and compares that merge base to the head. The engine reuses the GitHub App, bounded repository scanner, dependency graph, Hangfire jobs and shared `AnalysisRuns` and `AnalysisFindings` tables. Each report retains the pinned revisions and its coverage gaps.

## Run an analysis

Apply the CodeRipple EF migration, enable Hangfire, and configure the GitHub App with read access to Contents and Pull requests. Connect the provider repository and open a PR so its webhook projects the internal PR ID. The connected repository's pull request list exposes that ID. Use the same-origin session and `X-DevShield-CSRF: 1` header for mutations.

Queue the run with this optional body:

```json
{
  "depth": 3,
  "contractPaths": ["docs/openapi.yaml"]
}
```

`depth` is 0–8. Omit `contractPaths` to use conventionally named checked-in JSON/YAML contracts discovered in the scans or changed-file inventory. Up to 12 exact configured paths are accepted. CodeRipple reads pinned repository content. CI-generated contracts are supported when committed as checked-in artifacts at the compared revisions. External artifact ingestion and attestation remain outside the current engine.

| Method and route below `/api/v1` | Returns |
| --- | --- |
| POST `/pull-requests/{id}/analyse-impact` | 202 with the queued run and an impact URL |
| GET `/analyses/{id}/impact` | Run state, source changes, affected repositories and projects, impact paths and coverage |
| GET `/analyses/{id}/dependency-graph` | A bounded graph with node revision, repository, project, dependency direction, confidence and explanation |
| GET `/analyses/{id}/api-changes` | Typed contract changes and compatibility classifications |
| GET `/analyses/{id}/schema-changes` | Typed EF migration observations with location and confidence |
| POST, GET `/repositories/{id}/consumer-mappings` | Create a relationship or list current visible provider mappings |
| DELETE `/consumer-mappings/{id}` | Retire a mapping for future analyses and record the action in the audit log |

All routes require `workspaceId` as a query parameter. Mapping creation accepts `consumerRepositoryId`, `method`, `route` and optional `consumerPath`. Both repositories must be connected and visible to the actor. A creator or workspace Reviewer/Owner with access to both repositories can retire the relationship. Shared report reads recheck access and remove hidden consumer nodes, edges and paths.

## Supported change analysis

- **Files and source.** The pinned comparison records added, modified, deleted and renamed paths. Roslyn compares class and record declarations, method signatures and bodies, DTO-suffixed types' properties, literal ASP.NET controller routes and HTTP verbs, and using directives. A property rename is represented by an old property removal and new property addition. Static MSBuild project/package references, package manifest dependencies and available indexed C#/TS reference edges are compared. Conditional compilation, aliases, generated code and complex runtime routing remain coverage limits.
- **OpenAPI.** Checked-in 3.0 JSON/YAML operations are compared by path and HTTP method. Supported changes include removed endpoints or methods, required request parameters and bodies, media types, response status codes, property removal, type, requiredness, enum and nullability changes, and nested object or array schemas. Bounded local references are resolved where supported. Changes are `Breaking`, `PotentiallyBreaking`, `NonBreaking` or `Unknown`. Request narrowing and removing guaranteed response information generally break the declared contract. A missing contract or unsupported composition yields incomplete verification. Runtime compatibility still depends on actual server and consumer behavior.
- **EF Core.** Roslyn inspects `Migration.Up` and compares invocation syntax against the base file. It reports newly introduced `DropColumn`, `DropTable`, `RenameColumn` and `AlterColumn`, including literal old/new type and nullability where available. An unconditional literal destructive operation is a confirmed static schema risk. Conditional operations, generic type hints and unclear prior metadata are potential risks. Existing edited migrations, builder aliases and raw SQL cannot establish the deployed schema. No migration runs on a customer database.

## Interpreting dependencies

CodeRipple reuses an exact-commit scan when available. Otherwise it runs the existing bounded indexers on that immutable revision. It traces reverse dependency edges from directly changed files, declarations and operations, within independent base/head snapshots. Cycles terminate. The report includes one deterministic shortest evidence path to each affected node. Distance zero is a direct change, distance one a direct dependent, and greater distances are downstream dependencies. Reference direction in an edge runs from consumer to dependency. The path starts at the changed root and follows edges in reverse.

Cross-repository analysis only uses declared provider-to-consumer mappings. CodeRipple pins a finished consumer scan when the run is queued. In mapped React/TS repositories it matches normalized HTTP verbs and literal relative paths, ignoring query strings and fragments at indexing time. Simple route parameters can match one path segment. Route constraints, dynamic values, arbitrary absolute URLs and unknown clients need an explicit mapping, preferably with a consumer file. Legacy scan profiles lack standalone HTTP call nodes. Scan consumers again to populate those nodes. A declared mapping without indexed evidence remains a low-confidence relationship. Graph evidence indicates possible downstream effects and does not establish a production failure.

Reports cap traversal at 500 nodes and 2,500 result edges, load up to eight relevant consumer graphs, and inherit the scanner and pinned Git comparison limits. Affected-repository and affected-project lists reflect the authorized graph the caller can see. Partial results retain supported findings together with coverage reasons. CodeRipple publishes advisory API results in this phase.

[OpenAPI 3.0.3](https://spec.openapis.org/oas/v3.0.3) · [EF Core migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/managing) · [Repository scanner](repository-scanning.md)
