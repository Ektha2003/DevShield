# Review record

The maintainer explicitly replied “Approve coordinated GitHub App and local secret rotation” after identification of three installations. A second explicit reply was “Approve the demo baseline and activate the new version”. No additional human QA or deployment sign-off is claimed.

The App and local secret were rotated without recording the key. Only the authorized demo received workflow and PR changes. Production, branch protection and SmartStock were unchanged. The external Actions token was restricted to reading contents. Automatic verification included signed and invalid events, replay, workspace isolation, modified recipes, wrong branch, cancellation, pending workflows and stale check publication.

The verification model does not attest to arbitrary shell dependencies or whether a test is meaningful. Explicitly protect project-specific test inputs. Unresolved C# calls at one test location remain visible on both sides. No merge outcome is inferred. The existing local process must be restarted to serve the expanded report fields. The [test record](../04-test/core-verification.md) identifies fixture, live and infrastructure coverage.
