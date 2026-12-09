# Architecture phase

Date 2026-12-08. Stages covered are Understand, Plan and Document.

The full master instruction is in the originating Codex chat. Verbatim excerpts follow.

> Do not generate the entire application in one session.

> Present the architecture and wait for approval before implementing application features.

Codex used PowerShell workspace inspection, official documentation search, patch authoring and documentation checks. Exact model and reasoning effort require manual confirmation.

The [root index](../README.md) lists the changed files. The design proposes independent engine results, a required IntentLock check, advisory CodeRipple, explicit consumer mappings and one Nginx TLS entry point.

`Get-Location; Get-ChildItem -Force; Test-Path AGENTS.md` located the empty target directory and returned False for AGENTS.md before authoring. `git status --short` reported that the folder was outside a Git repository. Commit, human approval, application tests, deployment and automation evidence remain pending.

The PowerShell documentation check enumerated files with `Get-ChildItem -Recurse -File -Filter '*.md'`, resolved each relative Markdown link using `Test-Path -LiteralPath $target -PathType Leaf`, and exited successfully with 15 Markdown files and zero broken relative Markdown links.
