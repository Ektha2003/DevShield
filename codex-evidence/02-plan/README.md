# Plan evidence

Date 2026-12-09. The originating Codex chat requested detailed planning and included this instruction:

> Do not start feature implementation until the architecture and MVP scope are approved.

Codex used workspace inspection, web research, Markdown authoring and Mermaid syntax validation. Exact model and reasoning effort require manual confirmation.

Changes are indexed in [the planning package](../../docs/planning/README.md) and [tracker](../../docs/progress.md). Proposed decisions include same-repo PR support, revisioned policy and intent, exact-head test verification, explicit consumer mappings, independently labeled risk and merge verdicts, and a Day 2 spike for provider and parser constraints.

The architecture and MVP await maintainer approval. Implementation, runtime verification, deployment and automation were outside this planning phase. A Git commit and human review remain pending for this package.

## Observed verification

- `git diff --check` exited successfully. Git emitted local line-ending conversion warnings.
- A PowerShell scan checked 25 Markdown files and found zero broken relative Markdown links. It counted 15 journeys, 15 schedule days and eight diagram blocks. `Select-String -Path docs/planning/delivery.md -Pattern '^\| A[0-9]{2}\b'` confirmed 13 acceptance gates after correcting the initial count expression.
- A temporary Node script ran `mermaid.parse` with Mermaid 12.4.1 on every Mermaid block in `docs/planning/architecture.md`. All eight parsed successfully. The temporary tool and its dependencies were installed outside the repository.
