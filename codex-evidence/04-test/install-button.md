# GitHub installation 403

2026-12-11. User reported “when i click on the install github app then this error is coming in the network tab”. Compared GitHubIntegrationRoutes with frontend/src/api.ts. The GET creates a challenge and requires X-DevShield-CSRF. Added the missing marker and revised Repositories.tsx error feedback.

From root, npm --prefix frontend run test passed 12 tests. npm --prefix frontend run lint and npm --prefix frontend run build passed. npm --prefix frontend run test:e2e -- -g "Install GitHub App" initially failed checking Sec-Fetch-Site on an intercepted request. The revised landing.spec.ts compares URL origins and checks the marker, method, workspace and redirect. One test passed. Simulated API and GitHub, SignalR intentionally blocked. Live browser headers and account installation remain unverified. GPT-6.2-astra, reasoning effort requires manual confirmation.
