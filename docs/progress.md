# Progress tracker

| Phase | Status |
| --- | --- |
| Architecture and evidence setup | Initial design used for foundation. Detailed architecture and MVP scope await approval. |
| Foundation | Backend schema and infrastructure implemented. PostgreSQL tests and native Hangfire smoke checks passed. Compose runtime pending. |
| Identity and GitHub integration | OAuth, sessions, installation, repository management and webhook intake implemented. Mocked PostgreSQL tests passed. Live GitHub verification awaits App configuration. |
| Repository scanning | Pinned source retrieval, C# and TypeScript indexing, graph APIs and job progress implemented. Verified with controlled fixtures and PostgreSQL. |
| IntentLock | Versioned intent and policy APIs, durable deterministic evaluation and audited exceptions implemented. Live workflow verification and Check Run publication pending. |
| CodeRipple | Pinned impact analysis, contract and EF comparisons, authorized consumer mappings and advisory APIs implemented. |
| Frontend, tests and demos | Pending |
| CI, VPS and recovery | Pending |
| Review and submission | Pending |

The backend foundation was authorized by the implementation request. The [detailed planning package](planning/README.md) governs review of the broader MVP scope. Open external inputs include GitHub application registration and demo repositories, DNS, VPS and off-host backup destination.
