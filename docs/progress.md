# Progress tracker

| Phase | Status |
| --- | --- |
| Architecture and evidence setup | Initial design used for foundation. Detailed architecture and MVP scope await approval. |
| Foundation | Backend schema and infrastructure implemented. PostgreSQL tests and native Hangfire smoke checks passed. Compose runtime pending. |
| Identity and GitHub integration | OAuth, sessions, installation, repository management and webhook intake implemented. Mocked PostgreSQL tests passed. Live GitHub verification awaits App configuration. |
| Repository scanning | Pinned source retrieval, C# and TypeScript indexing, graph APIs and job progress implemented. Verified with controlled fixtures and PostgreSQL. |
| IntentLock | Versioned intent and policy APIs, durable deterministic evaluation and audited exceptions implemented. Live workflow verification pending. |
| CodeRipple | Pinned impact analysis, contract and EF comparisons, authorized consumer mappings and advisory APIs implemented. |
| Unified PR analysis | Durable unified runs, retry and cancellation, combined risk, trusted regression evidence, Check Run publishing, SignalR progress and dashboard APIs implemented. Release build and PostgreSQL-backed mocked-GitHub tests pass. Live GitHub validation awaits an authorized fixture repository and App. |
| Frontend, tests and demos | React product UI implemented against local backend OpenAPI. Light theme is the default with persistent dark mode. Integration review corrected scan inventory response handling and enriched typed OpenAPI response metadata. Latest independent QA run: .NET build and tests passed (62 passed, 11 PostgreSQL-dependent skipped); frontend typecheck, lint, 11 unit tests, 3 Playwright tests, production build and audit passed. Authenticated GitHub/database integration remains blocked by missing local configuration. See [integration matrix](frontend-backend-integration-matrix.md), [verification report](frontend-backend-integration-verification.md), [integration evidence](../codex-evidence/11-frontend-backend-integration.md), [theme evidence](../codex-evidence/10-light-theme.md) and [frontend evidence](../codex-evidence/09-frontend.md). |
| Independent QA and security review | Added controlled .NET/React apps and 31 before/head fixtures. Final run on .NET 10.0.16: 62 backend tests passed, 11 PostgreSQL-dependent tests skipped; 11 frontend unit and 3 browser tests passed. Fixture metrics: 18 TP, 0 FP, 9 TN, 0 FN across 27 determinate scenarios; 4 unknown; 363.22 ms observed once. Fixed high-severity .NET cryptography advisory and vulnerable controlled-fixture Vite; NuGet/npm audits now clean. Docker, GitHub credentials and a disposable DB remain unavailable. See [test report](test-report.md), [security review](security-review.md), [benchmarks](benchmark-results.md), [limitations](known-limitations.md), [QA evidence](../codex-evidence/04-test/README.md) and [review evidence](../codex-evidence/05-review/README.md). |
| CI, VPS and recovery | Pending |
| Review and submission | Pending |

The backend foundation was authorized by the implementation request. The [detailed planning package](planning/README.md) governs review of the broader MVP scope. Open external inputs include GitHub application registration and demo repositories, DNS, VPS and off-host backup destination.
