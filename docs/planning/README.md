# DevShield product and architecture proposal

**Status: awaiting approval of this detailed architecture and MVP scope.** The existing foundation is the starting point. All proposed functionality in this package is subject to approval and verification.

| Document | Review focus |
| --- | --- |
| [Journeys](journeys.md) | Fifteen user and system journeys from onboarding through reporting |
| [Requirements and scope](requirements.md) | Mandatory, optional and commercial scope, permissions and non-functional targets |
| [Analysis patterns](analysis-patterns.md) | Supported rules, blind spots and verdict logic |
| [Architecture diagrams](architecture.md) | Eight diagrams and integration decisions |
| [Acceptance and schedule](delivery.md) | Measurable gates, fixtures and a 15-day delivery sequence |
| [Existing tools](tool-research.md) | Source-backed comparisons and implications |

The existing requirements, API, persistence, and deployment documents remain design baselines. Where this proposal makes a more specific decision, reconcile the baseline before implementing the affected feature. The proposed additions include tenant bootstrap and membership administration, a repository connection action, scan status endpoints, and a distinct graph baseline model.

Approval decisions: confirm the same-repository PR boundary, hard-blocking protected paths, exact-head trusted test recipe, explicit consumer mapping, and the single-VPS deployment and recovery targets. Resolve the merge-check publication spike in the schedule before claiming enforcement.
