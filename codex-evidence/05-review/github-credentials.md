# GitHub credentials security review — 10 December 2026

## Confirmed fix

- **High, fixed:** App JWTs were signed with the OAuth Client ID in the `iss` claim. GitHub requires the numeric App ID. The implementation and fixture assertion now use `GitHub:AppId`; the supplied real App key was accepted by GitHub's read-only `GET /app` endpoint.
- **High, fixed:** The login 503 guard requires HTTPS `GitHub:PublicOrigin` and at least 32 bytes of `Auth:SigningKey`. `PUBLIC_BASE_URL` was not an application key, and the supplied HTTP origin would be invalid. Local configuration now uses the source's actual keys and the same HTTPS browser/callback origin.
- **Medium, fixed:** Development CSRF configuration allowed `http://localhost:5173` while the frontend is now HTTPS. That exception was removed; test coverage confirms HTTP and foreign origins are rejected.
- **Medium, fixed:** Proxy headers were emitted by Nginx but not processed by ASP.NET Core. The API now processes X-Forwarded-For/Proto before application middleware and honors only loopback or explicit known proxy IPs. Production must set the exact Nginx IP; no blanket trust of forwarded headers is enabled.

## Remaining security actions and limits

- **High, action required:** OAuth client secret, webhook secret and JWT signing material were pasted into the prompt. Rotate all three before production use. The supplied GitHub App private key file itself was not read into evidence or committed; the PEM was parsed locally and its key contents were never printed.
- .NET User Secrets are local development storage outside the repository, not encrypted production secret storage. Production credentials belong in protected server environment/secret files with restrictive permissions and read-only key mounts.
- GitHub accepted an App JWT, but its read-only App response has no `setup_url` and there are currently zero App installations. No installation access token, authorized repository, scan, PR read or Check Run could be verified live. Configure the setup URL before testing installations.
- OAuth authorization redirect reached GitHub sign-in; no human consent, callback exchange, live user/workspace creation or logout was exercised. Automated PostgreSQL-backed flow tests did exercise these paths against the mocked GitHub provider.
- The exact local URLs are documented. GitHub App OAuth callback/setup settings and repository selection remain manual external configuration. Docker/production Nginx forwarded-header behavior was source-reviewed only, not runtime-tested.
- Model/reasoning selections require manual confirmation. Human review is pending.

Implementation commit: `71fe446`. Evidence updates are committed and pushed separately.
