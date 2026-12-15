# Homepage readability and spacing

15 December 2026 · [UI commit 783294b](https://github.com/Ektha2003/DevShield/commit/783294b12b9f7a191da2ff3e146264bcb22676be) on `fix/bugs`. Codex, GPT-6. Exact variant and reasoning effort require manual confirmation. Human review pending.

## Prompt excerpt

> update the this URL page design as well the words must be clearly visible and the side space is extra no need remove the extra spacing from this page

## Changes

The public homepage used a 1,440px cap plus 5.5vw padding on each side. Some example report labels were 9–12px. The goal was to make the page use the available width, keep text legible and preserve sign-in and workspace navigation.

Moved the public page from `frontend/src/App.tsx` and `frontend/src/App.css` into `frontend/src/Landing.tsx` and `frontend/src/landing.css`. The new layout uses 16–44px side padding, 18–22px introductory copy and a labeled illustrative report. Mobile navigation retains all product links. No server, credentials or schema changes.

Updated `frontend/src/App.test.tsx` and `frontend/e2e/landing.spec.ts`. Playwright used a separate local Vite instance with controlled authentication responses. The tests cover the GitHub link destination, visible navigation, the workflow anchor, type sizes and overflow at 320, 390, 768, 1024, 1366 and 1920 pixels. The workspace entry test uses a simulated signed-in user. Live OAuth was outside this UI check.

## Commands and outcomes

| Command from repository root | Result |
| --- | --- |
| `npm --prefix frontend run test:e2e -- landing.spec.ts --grep "homepage|public landing"` | 3 passed, including the check for serious or critical axe violations |
| `npm --prefix frontend run typecheck` | Passed |
| `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend run test` | Initially 44 passed, 1 failed because the engine names appear in the preview and headings. Changed the test to query the actual headings. Rerun passed all 45 across 9 files. |
| `npm --prefix frontend run build` | Passed |
| `npm --prefix frontend run test:e2e` | 23 passed in 50.3 seconds |
| `git diff --cached --check` | Passed |
| `git push origin HEAD:refs/heads/fix/bugs` and `git ls-remote origin refs/heads/fix/bugs` | Remote matched the UI commit |
| `gh run watch 49475264131 --exit-status --interval 10` | [Isolated Compose smoke test](https://github.com/Ektha2003/DevShield/actions/runs/49475264131) passed with a Node 20 deprecation warning on the checkout action. |

To reproduce the layout screenshots in PowerShell, set `$env:HOME_SCREENSHOTS = Join-Path $env:TEMP 'devshield-home-design'` before the Playwright command. Reviewed desktop and mobile captures locally. No screenshots or session data were committed.
