# Existing tools research

Primary documentation reviewed on 2026-12-09. This is a documentation comparison. Runtime behaviour, licensing and market coverage were outside the research scope.

| Tool | Verified documented capability | DevShield planning implication |
| --- | --- | --- |
| GitHub CODEOWNERS and rulesets | CODEOWNERS can require review by owners of changed paths. Rulesets support required checks and expected source selection. [CODEOWNERS](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-code-owners) · [Rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets) | Reuse GitHub merge protection. Keep the app policy and evidence independently auditable. |
| GitHub dependency review | Reviews dependencies changed by a PR and can surface vulnerable versions. It can be required for merging. [Dependency review](https://docs.github.com/en/code-security/concepts/supply-chain-security/dependency-review) | Treat dependency vulnerability review as a complementary capability. Scope CodeRipple to supported impact analysis. |
| SonarQube Server | PR analysis reports issues introduced by the PR, uses new-code quality gate conditions and can report the gate on a DevOps platform. [PR analysis](https://docs.sonarsource.com/sonarqube-server/2025.4/analyzing-source-code/pull-request-analysis/introduction) | Test whether the DevShield check explains the governing intent or contract rule and identifies a reproducible revision. |
| oasdiff | Documents an OpenAPI breaking-change CLI and PR-based contract review with approval and audit capabilities in its Pro offer. [oasdiff](https://www.oasdiff.com/) | Use the explicit supported-pattern table to set expectations for the narrower MVP contract comparison. |
| Nx affected | Documents using Git changes and a project graph to identify affected projects and run relevant tasks. [Nx affected](https://nx.dev/docs/features/ci-features/affected) | Show why a path is affected. Label manually mapped consumers and source-derived edges in the report. |

The product thesis to test is whether reviewing approved scope, trusted test evidence and a downstream impact path in one PR flow helps a small team make a merge decision. The sources establish overlap and integration options. Market uniqueness, comparative accuracy and time savings require separate research.
