# MVP acceptance criteria

All gates are pending. Capture results with source revisions and supporting evidence.

| Gate | Required outcome | Verification |
| --- | --- | --- |
| A1 | OAuth sign-in works, granted repositories are visible, and known IDs cannot expose another tenant's runs, graph or hub events. | Integration tests and sign-in smoke check |
| A2 | A reviewer approves an intent revision. An allowed edit passes and an out-of-scope edit or protected rename gives path evidence. | Unit tests and demo PRs |
| A3 | Contract invariant and configured test failures block. Missing or wrong-SHA results report incomplete and block by the deadline. | Integration tests and GitHub metadata |
| A4 | C# and TS fixtures produce dependency edges. A supported contract change shows a consumer path, source and risk reason. | Analyzer fixtures and demo PR |
| A5 | A supported destructive PostgreSQL change is reported and unsupported DDL leaves a verification gap. | Migration fixtures |
| A6 | Checks attach to the intended head, retries converge and branch protection requires IntentLock. | GitHub demo and retry integration tests |
| A7 | Users can approve intent and inspect findings and impact. The browser refreshes status on reconnect. | Playwright and manual keyboard review |
| A8 | HTTPS routes and SignalR work, internal ports are inaccessible publicly and database data persists across releases. | VPS smoke checks |
| A9 | A backup restores separately and a compatible previous release can be redeployed. Record recovery duration. | VPS recovery drills |
| A10 | All eight lifecycle stages have links to real activity and remaining limitations. | Human evidence review |
