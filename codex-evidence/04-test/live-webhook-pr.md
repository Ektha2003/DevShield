# Live webhook verification for demo PR 1

## Scope and controls

> Please continue testing the automatic webhook-triggered PR analysis on the live VPS using demo PR #1 and fix any remaining issues. Do not modify SmartStock.

> Approve one empty commit on demo PR #1

Used GitHub CLI, Git, PowerShell, the signed-in DevShield browser, isolated Playwright fixtures and the main release workflow. Model identifier and reasoning effort require manual confirmation. Only the authorized demo branch received a commit. No manual DevShield sync, analysis or retry requests were made during the webhook tests. No GitHub App configuration or required-check settings changed. All times below are UTC on December 18, 2026.

## Observed behavior before the frontend fix

- Verified a healthy release `74d607f` and an open same-repository PR. Baseline production check 155088517787 had completed before this test.
- Reran the reviewed checkout workflow on head `ac685ddbf`. [Attempt 2](https://github.com/Ektha2003/DevShield-Checkout-Demo/actions/runs/49326983461/attempts/2) succeeded and uploaded its attempt-specific artifact. Two signed workflow deliveries were recorded and processed. A fresh [production check](https://github.com/Ektha2003/DevShield-Checkout-Demo/runs/155092958743) started at 11:09:04 and completed at 11:09:27. The report showed four passed tests.
- Verified the base, head, repository ID and branch again. Created [one empty commit](https://github.com/Ektha2003/DevShield-Checkout-Demo/commit/e154df85867c012991f600366ffe786c747f0335) with the prior commit as sole parent and its identical tree. Fast-forwarded only the demo PR branch with force disabled. The GitHub comparison returned one commit ahead, zero behind and zero changed files. The base stayed `588395ea2`.
- The production history recorded push at 11:10:18 and pull_request at 11:10:20 plus three workflow_run deliveries. All were processed. The existing PR page advanced to `e154df858` and showed a queued report without manual sync. The history exposes event type, not the exact pull_request action. The fast-forward and changed head establish the synchronization scenario.
- [Checkout regression](https://github.com/Ektha2003/DevShield-Checkout-Demo/actions/runs/50282972948/attempts/1) succeeded. The final workflow event was processed at 11:12:03. The [production check on the new commit](https://github.com/Ektha2003/DevShield-Checkout-Demo/runs/155094610817) went from in progress with no conclusion to completed and neutral between 11:12:05 and 11:12:28. GitHub listed one production check for this head. IntentLock and four trusted tests passed. CodeRipple reported two potential impacts and two incomplete C# invocation findings. The result was partial with medium risk and no confirmed violations.
- Two direct HTTPS ping requests with fresh delivery IDs, an empty JSON object and either a missing or deliberately invalid signature returned HTTP 401. No real signing material was accessed.
- Defect observed in the browser. Completion superseded an earlier queued report without changing the head SHA. The expanded PR card still linked to that cancelled report after the delivery was processed. The historical page did not offer the current report. GitHub's production check already linked to the correct replacement.

## Correction

[3693ee0](https://github.com/Ektha2003/DevShield/commit/3693ee00d9349c8ac65de69d3a8c0782d10dcd5c) updates App.tsx, PullRequestCard.tsx, the two browser suites and the frontend guide. The client refreshes on analysis progress, polls expanded cards and resolves the latest analysis again on ordinary clicks. Historical reports can open the current analysis. Verified job links include the exact workflow attempt. Evidence for another head is excluded. No API or database migration was needed.

## Commands

- `gh pr view 1 -R Ektha2003/DevShield-Checkout-Demo --json state,baseRefOid,headRefOid,headRefName,isDraft,files`
- `gh run rerun 49326983461 -R Ektha2003/DevShield-Checkout-Demo` after checking the workflow, head, PR association and existing attempt.
- `gh api` against the demo Git commits and refs endpoints with the verified tree, parent and non-force update. This was a one-time approved write. Do not repeat it as a routine verification step.
- `gh api repos/Ektha2003/DevShield-Checkout-Demo/compare/ac685ddbfd653af4d2944663b0f75ebb64722d06...e154df85867c012991f600366ffe786c747f0335 --jq '{status,ahead_by,behind_by,total_commits,changed_files:(.files|length)}'`
- `gh api 'repos/Ektha2003/DevShield-Checkout-Demo/commits/e154df85867c012991f600366ffe786c747f0335/check-runs?filter=all&check_name=DevShield&per_page=100' --jq '[.check_runs[]|select(.app.slug=="devshield-production-970847")|{id,status,conclusion,started_at,completed_at,head_sha}]'`
- In frontend, `npm run typecheck`, `npm run lint`, `npm test`, `npm run test:e2e -- --grep 'same-head workflow|historical webhook|sync refreshes|wide PR cards|mobile actions|pending GitHub'`. Passed 45 Vitest tests and six selected Playwright tests.

## Production verification after the fix

- `gh run view 50283837983 -R Ektha2003/DevShield --json conclusion,headSha,updatedAt` confirmed the [main release](https://github.com/Ektha2003/DevShield/actions/runs/50283837983) succeeded for `3693ee0`. The release ran 7 receiver, 60 unit, 55 integration, 45 Vitest and 29 Playwright tests, 196 in total. The container smoke test and deployment succeeded. The production health endpoint returned HTTP 200.
- In the signed-in production browser, followed **View latest report** from the superseded report and **Latest report** from the expanded demo PR card. Both opened the same replacement for head `e154df858`. The report showed neutral, four passed, zero failed and zero skipped, and linked to run 50282972948 attempt 1. GitHub still listed one completed neutral DevShield check and a successful checkout regression for that revision.
- This retest used the existing live reports. The automated browser suite exercised replacement while a card stayed open. No additional live commit or manual analysis was used. The two unresolved invocation findings remain explicit limitations.
