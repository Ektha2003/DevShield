# Proposed SmartStock verification

This directory is a review package. No files were changed in the target repository. No target code was executed. A read-only GitHub App inspection of the default branch on 14 December 2026 found these inputs.

| Component | Observed configuration |
| --- | --- |
| .NET 10 | `backend/SmartStock.sln`, API, Core and Infrastructure projects under `backend/src` |
| Tests | `backend/tests/SmartStock.Tests/SmartStock.Tests.csproj`, xUnit 2.9.3, including authentication, business isolation, product validation and PostgreSQL transaction tests |
| Browser application | JavaScript React with Vite in `frontend`, npm lockfile and dev, build and preview scripts |
| Type checking | No TypeScript project or typecheck script observed. A TypeScript pass cannot be reported. |
| Regression options | No Actions workflow, job IDs, runs or artifacts available at inspection. No frontend test script observed. |

## Review before installing

1. Obtain separate approval to change SmartStock. In the test project replace the local connection constant in `TestDbContextFactory.cs` with the following property. Check that every database test uses the factory. Use only disposable PostgreSQL instances. Retire any real credential previously stored in source.

   ```csharp
   private static string PostgresTestConnectionString =>
       Environment.GetEnvironmentVariable("CI_TEST_DATABASE")
       ?? throw new InvalidOperationException("Set CI_TEST_DATABASE to a disposable test database.");
   ```

2. Review the formatter cases and put `formatters.test.mjs` under `frontend/tests/`. Place `regression.yml` at `.github/workflows/regression.yml`. Review and protect both files, test sources, build definitions and manifests on the target branch. Do not combine baseline changes with the PR being verified.
3. Run this recipe on GitHub-hosted Linux runners only. It uses an ephemeral loopback PostgreSQL container on the runner and a random job-scoped password. No database, GitHub App or deployment secrets are needed. The backend command runs both unit and integration tests and the report requires an executed PostgreSQL test. The frontend runs a Vite build and Node's built-in test runner. The artifact contains numeric counts and identity fields only.
4. After the new workflow exists and has run on the approved base, choose **Application regression** in the intent wizard. Review its exact commit, select artifact prefix **application-regression**, approve the baseline, then activate a linked intent for a separate eligible PR. Push a fresh branch revision if there is no eligible run.
5. This proposal has only passed syntax and static checks in DevShield. Confirm database prerequisites, package installation, the TRX test names and artifact output with a controlled hosted run before requiring it. Neither the proposal nor a green build alone proves a regression was tested.
