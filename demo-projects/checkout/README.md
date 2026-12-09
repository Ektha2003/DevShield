# Checkout pipeline demo

This fixture contains an ASP.NET Core checkout endpoint, a checked-in OpenAPI contract, a React consumer and two regression suites. Copy this directory into the root of a disposable, same-repository GitHub test project to run the full DevShield flow.

## Local baseline

Run these commands from this directory.

```sh
dotnet test tests/Checkout.Tests.csproj -c Release
npm --prefix web ci --ignore-scripts
npm --prefix web test
```

The .NET suite exercises zero, partial and full discounts. The React suite verifies the consumer's POST contract and rendered total.

## Live walkthrough

1. Push the baseline to `main` in a disposable repository. Include `.gitattributes`, `.github/workflows/devshield-regression.yml` and `web/package-lock.json`. Keep the workflow on the default branch so it appears under Actions.
2. Configure the DevShield GitHub App, grant Checks write permission, and install it only on the fixture repository. Use a reachable HTTPS DevShield instance with PostgreSQL and Hangfire enabled. Connect the repository and start the initial scan. [GitHub App setup](../../docs/github-app-setup.md)
3. Create a feature branch with a harmless edit to `web/Checkout.js` and open a same-repository PR to `main`. DevShield should project a PR and report the missing intent until approval.
4. Create and activate an intent for that PR. Set the allowed path to `web/**` and protect `api/CheckoutController.cs`. Add a required regression test with the numeric workflow ID, path `.github/workflows/devshield-regression.yml`, exact job name `Checkout regression`, and artifact prefix `checkout-regression`. Get the workflow ID with `gh api repos/OWNER/REPO/actions/workflows/devshield-regression.yml --jq .id`. Compute the digest from the Git blob with `git show main:.github/workflows/devshield-regression.yml | sha256sum` in Bash or Git Bash.
5. In **Actions → DevShield checkout regression → Run workflow**, select the feature branch. Compare the workflow SHA, PR head, and DevShield report SHA. Wait for the completion webhook and the next generation's check. The authenticated regression API should show two passing suites if the baseline tests pass. Verify the final check and report before enabling the required status check.
6. Push a second commit that changes the checkout route in `api/CheckoutController.cs` and updates `api/openapi.json` to move the path. Dispatch the workflow on the new head. Expect a confirmed scope violation, a protected-path violation, and CodeRipple evidence that the previously supported route was removed. Query `/api/v1/analyses/{id}/dependency-graph` to inspect any supported indexed consumer paths. The old workflow run is ineligible for the new head.
7. Restore the route and contract on another commit. Dispatch again and check the latest run, Check conclusion, and analysis history. Optionally redeliver the same GitHub delivery to observe deduplication. Record the actual PR, run and check links in the evidence pack.

The fixture workflow has read-only contents permission, GitHub-hosted isolation, pinned actions and credential-free checkout. Use the App's required check configuration to enforce merging. [Unified pipeline and check policy](../../docs/pull-request-pipeline.md)
