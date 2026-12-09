# Repository scanning and indexing

A scan pins a connected GitHub repository's numeric identity, default branch head commit and tree. It stores file inventory, symbol and endpoint metadata, and a dependency graph under the repository, workspace and pinned scan. Raw blobs, source snippets, package configuration bodies and contract documents stay out of PostgreSQL.

## Run locally

1. Give the DevShield App **Contents: Read-only** and authorize the selected repository. [GitHub App setup](github-app-setup.md)
2. Apply EF migrations and enable the PostgreSQL-backed Hangfire worker. Compose builds the trusted Node analyzer dependency into the API image.
3. For native development or integration tests, run `npm --prefix tools/typescript-analyzer ci --ignore-scripts` once to install the trusted tool's pinned dependency. Set `Scan__TypeScriptToolPath` to the absolute trusted `index.mjs` path when running outside the checkout. The Node executable must be on the server path.
4. POST to the scan endpoint using a signed-in DevShield account with repository access. Use the same-origin CSRF header `X-DevShield-CSRF: 1`. The worker polls durable pending scans once a minute and rechecks access before retrieval and persistence. A repeated request for the same commit and scan profile reuses its scan ID. Failed or cancelled scans can be queued again. A new commit or changed profile creates a new snapshot.

## Endpoints and progress

All routes are below `/api/v1/repositories/{id}` and take the internal repository ID and a `workspaceId` query parameter.

| Request | Result |
| --- | --- |
| `POST /scan` | Resolves pinned metadata and returns the scan status and a status location for queued work. |
| `GET /scans`, `GET /scans/{scanId}` | Scan history or detail including status, progress, commit and machine-readable coverage. History supports cursor pagination. |
| `GET /files`, `GET /symbols`, `GET /endpoints` | Paginated metadata. Use `scanId` to select a snapshot, otherwise uses the latest completed or partial scan. |
| `GET /dependencies` | Bounded nodes and edges. Supply `root` as a node UUID to trace reverse dependencies, optionally with `depth` (0–8) and `maxNodes` (1–500). The response includes `truncated` when a traversal or response bound is hit. |

Listen for `RepositoryScanProgress` on the authenticated `/hubs/analysis` connection. The worker rechecks the requesting user's repository visibility before publishing state, including at 5%, 45%, 75% and completion. On reconnect, fetch authoritative status via REST.

## Supported observations

| Input | Findings and confidence |
| --- | --- |
| C# and supported EF migration files | Roslyn indexes namespaces, classes, interfaces, constructors, methods, properties and DTOs named with a DTO suffix. Within each discovered .csproj directory, it resolves eligible inheritance, interface implementation, parameter/property/return types and invocation targets to indexed source declarations. Controller attributes supply literal HTTP methods and route templates as syntax evidence. Recognized migration builder schema calls are syntax observations. |
| TypeScript, TSX, JavaScript and JSX | A trusted TypeScript Compiler API tool indexes static relative imports and exports, named functions and function-valued declarations, classes, interface/type declarations, and PascalCase functions with visible JSX. Virtual in-memory resolution supports matching local files and in-snapshot type references. Literal fetch and common axios verb calls supply syntax evidence. |
| .csproj, .sln and .slnx | The scanner indexes files and literal project-reference paths to discovered projects. XML parsing forbids DTDs and external resolution. |
| package.json and tsconfig.json | Indexed as file metadata. Analyzer settings are fixed and the scanner does not load repository compiler configuration or plugins. |
| Conventionally named OpenAPI JSON or YAML | Names containing openapi or swagger are checked for OpenAPI 3.0. Top-level literal operations become contract evidence. YAML aliases, external reference expansion, runtime verification and compatibility comparison are outside this index. |

Edges carry **Inventory**, **Syntax**, **Static**, **Contract** or **Semantic** provenance. A literal relative API call connects to one matching indexed endpoint by method and exact path. An absolute HTTP(S) call without URL credentials records a consumer node storing just the origin. Ambiguous, dynamic and unresolved matches produce coverage limitations. The graph contains repository, project, file, class, method, endpoint, DTO, React and consumer nodes alongside supporting symbol kinds.

Roslyn uses regular C# syntax, a trusted runtime reference and no builds or restores. It does not resolve project-reference semantics, generated code, dynamic dispatch, reflection or runtime dependency injection. TypeScript ignores package dependencies, aliases and computed imports. Literal endpoint matching does not expand route templates, infer runtime routing or discover other repositories. Findings provide an explanation for the supported pattern and can miss dependencies outside that model.

## Limits and security

| Setting | Default |
| --- | --- |
| `Scan__MaxRepositoryKiB` | 250,000 KiB estimated GitHub repository size |
| `Scan__MaxFileBytes` | 512 KiB per blob |
| `Scan__MaxFiles`, `Scan__MaxTotalBytes` | 1,000 blob requests, 20 MiB aggregate selected blob size |
| `Scan__MaxTreeRequests`, `Scan__MaxSeconds` | 100 subtree calls after recursive fallback, 120-second worker deadline |
| `Scan__MaxNodes`, `Scan__MaxEdges` | 10,000 graph nodes, 30,000 graph edges |
| `Scan__ExcludedDirectories__0`, etc. | Additional path segment names to exclude, case insensitive |

The GitHub gateway uses per-repository installation tokens restricted to Contents read. It uses immutable tree/blob identifiers, validates path and file type before requesting a blob, and avoids traversing excluded directories in the subtree fallback. App installation repository pagination and shared rate-limit handling continue to apply. The Git Trees API uses subtree retrieval for truncated results. Embedded binary data, LFS pointers, symlinks, submodules, common credential paths and generated files are excluded. Allowlisting and metadata-only storage reduce exposure but do not constitute a secret scanner.

Source is passed to the TypeScript tool over stdin as data. It has an empty credential environment, restricted file reads, no subprocess permission, bounded heap/output and virtual source files. It never installs or runs code from scanned repositories. The production Docker build uses Node 26, whose permission model also denies network access when it is not granted. Native Node 24 can run the fixture checks with file and child-process restrictions, and its permission model does not enforce network denial. The trusted analyzer has no network retrieval code. Node permissions are a protection layer for trusted tool code. [Node permissions](https://nodejs.org/api/permissions.html)

A scan is **Partial** when recorded limits, unsupported patterns or incomplete retrieval leave coverage gaps. If GitHub throttles a scan before it can collect files, the pending scan backs off using the provider's retry window. Immutable snapshots retain provenance and prevent a later branch change from rewriting what was indexed. [GitHub Trees](https://docs.github.com/en/rest/git/trees) · [TypeScript Compiler API](https://github.com/microsoft/TypeScript/wiki/Using-the-Compiler-API)
