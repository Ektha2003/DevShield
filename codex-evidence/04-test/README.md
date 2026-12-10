# Test evidence — 10 December 2026

Prompt excerpt: “Create controlled .NET and React sample applications. Create reproducible pull request or commit fixtures representing at least 20 valid and invalid change scenarios… Measure actual true/false positives and negatives, execution time and supported scenario coverage.”

- Created controlled API and React/TypeScript consumer in `tests/Fixtures/ControlledApps`.
- Added 31 before/head scenario fixtures in `tests/Fixtures/PullRequestScenarios/scenarios.json`, executed by the real analysis engines in `ReviewScenarioFixtureTests`.
- Actual final patched-runtime outcome: 18 TP, 0 FP, 9 TN, 0 FN; 4 incomplete/unknown excluded; fixture precision 100%, recall 100%, elapsed 363.22 ms. These metrics apply only to this constructed test set.
- Backend full suite on .NET 10.0.16: 62 passed, 11 skipped, 0 failed; skip reason is unavailable disposable PostgreSQL (`DEVSHIELD_TEST_POSTGRES`). Frontend: 11 unit and 3 Playwright tests passed; typecheck/lint/build/audit passed.
- Exact commands, limitations and scope: [`docs/test-report.md`](../../docs/test-report.md), [`docs/benchmark-results.md`](../../docs/benchmark-results.md), [`docs/known-limitations.md`](../../docs/known-limitations.md).
- QA implementation commit `3db26a50379885e95c648b19b789c42fba4366cb` was pushed to `origin/main`; `git ls-remote origin refs/heads/main` returned the same SHA.
- Model/reasoning settings: requires manual confirmation. No live GitHub credentials, database service, Docker build, or production sample repository was used.
