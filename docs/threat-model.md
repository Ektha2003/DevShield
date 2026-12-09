# Security threat model

Protect identities, GitHub installation access, private source, findings, deployment credentials and backups. Boundaries include browser to reverse proxy, API to tenant-scoped storage, GitHub to webhook, analysis to untrusted inputs, runners to GitHub and CI to the VPS.

| Threat | Control and verification |
| --- | --- |
| Cross-tenant access | Scope queries, jobs, graph slices and hub subscriptions by membership and repository grants. Exercise cross-tenant IDs and revoked access in integration tests. |
| Forged or replayed events | Verify HMAC-SHA256 over raw payload with constant-time comparison, cap size, deduplicate delivery IDs and recheck installation authorization. Test invalid signatures and duplicate deliveries. |
| Session abuse | Validate single-use OAuth state and local redirects. Use short-lived JWT in Secure HttpOnly SameSite cookies with revocable session ID, anti-CSRF tokens for mutations and origin validation for hubs. Test callbacks and cross-site writes. |
| Untrusted source and parser exhaustion | Fetch through constrained GitHub endpoints, validate paths, avoid build scripts, refuse remote OpenAPI refs, and cap bytes, files, graph size and runtime. Run the parser as non-root without credentials or network access through a restricted process/container boundary. Test limits and malformed data. |
| Misleading test results | Use a configured workflow from a trusted base revision with protected review. Run untrusted code on GitHub-hosted runners with minimum permissions, without application/deploy secrets or privileged artifact consumers. Verify provider metadata, repository, workflow identity, event and tested commit. If workflow provenance or the exact analyzed head cannot be established, record incomplete. |
| Credential or data disclosure | Short-lived installation tokens, minimum GitHub App permissions, GitHub secret storage, redacted logs and source excerpts, bounded retention and encrypted backup copies. Review logs and restore access. |
| Spoofed proxy or deploy compromise | Trust a fixed proxy address, overwrite forwarded headers, enforce host allowlist and HTTPS, pin SSH host keys, gate deploys to protected refs and use digest-pinned images. Inspect public routes and deployment logs. |

Use GitHub App read access for metadata, contents, pull requests and Actions, plus Checks write. Separate OAuth user identity from installation authority. Do not grant test runners access to deploy jobs. The single VPS is an availability and security boundary. Host loss requires a verified backup stored outside the VPS.

[GitHub webhook validation](https://docs.github.com/en/webhooks/using-webhooks/validating-webhook-deliveries) · [GitHub Actions secure use](https://docs.github.com/en/actions/reference/security/secure-use)
