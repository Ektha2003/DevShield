# Acceptance and 15-day schedule

All targets are proposed. Record actual commands, inputs, timings, GitHub links and observed outcomes. Reopen or explicitly renegotiate a failed mandatory gate before declaring the MVP complete.

| Gate | Measurable pass condition |
| --- | --- |
| A01 Identity | First OAuth login creates one user and personal tenant. Repeat login creates neither again. Invalid/replayed state fails. Logout revokes the session. Test Developer, Reviewer, Owner and one cross-tenant actor across REST and hub subscriptions. |
| A02 Installation | Connect two selected ecommerce repositories. A third, ungranted repo is rejected. A forged or mismatched setup callback fails. A simulated removal revokes reads and prevents further fetch/publication. |
| A03 Scan and graph | Pin each repo's scan SHA. Resolve at least one C# edge and one TypeScript edge in known fixtures. Graph table and interactive view show identical sampled paths. A capped fixture marks incomplete. |
| A04 Intent and policy | A Developer creates a revision, a Reviewer approves it, and a stale revision update fails. A protected rename fixture blocks when either old or new path matches. |
| A05 Queue integrity | Send ten copies of one delivery plus an out-of-order older delivery. Restart the worker after claim. Verify no lost work, one result per fingerprint, and no older projection supersedes the new head. Reject an invalid signature. |
| A06 IntentLock decisions | Allow an in-scope change with passing evidence. Block an out-of-scope change, a protected path change and a required contract invariant violation. Required missing evidence waits, then fails with incomplete reason. Use a fake clock to cover the deadline. |
| A07 CodeRipple | Remove a fixture operation and show one authored consumer link and one downstream graph path. Detect a supported column drop. An unsupported DDL fixture is marked incomplete. Test a cycle and cap. |
| A08 Regression | Verify exact-head success, trusted failure, wrong SHA, altered recipe, cancellation and missing run. Only exact-head trusted passing jobs satisfy the requirement. Show one real GitHub-hosted demo run. |
| A09 GitHub enforcement | Observe two checks on the right head. Configure IntentLock as the required check and verify a blocked PR and passing PR. Reconcile a simulated uncertain create. Demonstrate same-head invalidation, shared-head handling, and protection with latest-base settings. |
| A10 Review and history | Keyboard-only review shows source and revision links. Create at least three historical runs and verify newest-first pagination, filters and supersession. Disconnect/reconnect refreshes the view from REST. |
| A11 Deployment and performance | Verify HTTPS routes, a hub connection, loopback-only app bindings, inaccessible public DB and persisted database after restart. Measure N03 with host specs and sample counts. |
| A12 Recovery | Restore an encrypted off-host backup into a separate database and compare sampled report records. Demonstrate prior digest rollback against a compatible schema. Record observed backup age and restoration duration. |
| A13 Evidence | Human reviewer can trace each of the eight competition stages to actual activities and verify the submission/demo materials. Unknown settings and unrun checks are identified. |

## Schedule

| Day | Work | Exit evidence |
| --- | --- | --- |
| 1 | Review journeys, pattern limits, architecture and scope. Confirm demo, GitHub and VPS ownership. | Maintainer approval recorded |
| 2 | Review existing foundation, rerun migration and local stack; spike GitHub check semantics, trusted runner recipe and parser isolation. | Compose smoke and spike outcomes |
| 3 | OAuth, sessions, tenant bootstrap, membership and grants. | A01 fixtures |
| 4 | Installation binding, connection, signed intake and durable queue. | A02 and A05 fixtures |
| 5 | Policy, intent and path evaluation. | A04 and path cases from A06 |
| 6 | Contract invariants, trusted regression evidence and IntentLock check. | A06, A08 fixtures |
| 7 | Baseline scanning and C#/TypeScript graph. | A03 fixtures |
| 8 | OpenAPI and PostgreSQL comparisons. | Compatibility fixtures |
| 9 | Consumer traversal, combined risk and CodeRipple check. | A07 and check reconciliation |
| 10 | React review, history, graph/table and SignalR. | A10 browser tests |
| 11 | Run two-repository end-to-end demo and verify GitHub protection. | A08 and A09 provider evidence |
| 12 | CI, GHCR build, secure SSH deployment scripts and VPS preparation. | Trusted workflow runs and image digests |
| 13 | Provision Ubuntu VPS, DNS and Certbot. Run deployment and timing checks. | A11 |
| 14 | Backup, restore and rollback drills. Fix blocking findings. | A12 and regression results |
| 15 | Review gates, publish documentation and package competition submission. | A13 and maintainer sign-off |

GitHub App registration, a protected test recipe, DNS, two demo repositories and a VPS are critical external dependencies. If behind, cut optional visuals and exports first. If the Day 2 spike cannot establish enforcement or runner provenance, escalate the exact gap for a scope decision. Never report a simulated check as live enforcement.
