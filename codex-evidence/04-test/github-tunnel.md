# Development tunnel and GitHub configuration

The maintainer asked to use their API dev tunnel after seeing “GitHub integration settings are incomplete.” Codex inspected the Vite proxy, the API configuration providers, and the separate credential requirements for sign-in and installation claiming. It checked setting presence without printing credentials.

The provided tunnel returned HTTP 200 from the live health endpoint. Both App authorization settings were initially absent locally. An authenticated read of GitHub's App metadata confirmed the numeric App ID and slug and supplied the public App client ID, which was saved to .NET User Secrets. The App client secret requires manual entry from the owner's GitHub App settings.

The local Vite override lives in the ignored file `frontend/.env.local`. The browser origin stays at `https://localhost:5173`. A browser-style request initially returned the tunnel's HTML interstitial. After configuring the Vite proxy for HTTPS Dev Tunnels, the same request returned the OAuth redirect. The development server used Node's system CA trust.

| Request through Vite | Observed result |
| --- | --- |
| GET /health | 200, plain text |
| GET /api/v1/auth/me | 401, ProblemDetails, without cookies |
| POST /hubs/analysis/negotiate | 401, ProblemDetails, without cookies |
| GET /api/v1/auth/github with HTML Accept header | 302 to GitHub authorization with the localhost HTTPS callback |

Verification commands included `dotnet build backend/DevShield.sln -c Release`, `dotnet test backend/DevShield.sln -c Release --no-build --filter FullyQualifiedName~GitHubGatewayTests`, and the frontend npm scripts `typecheck`, `lint`, `test` and `build`. The backend build passed with zero warnings and errors. All four gateway tests and all 18 frontend tests passed. The frontend production build issued its existing React compiler directive warning.

The checks exercised the authorization redirect. Completing live GitHub consent and binding an existing installation still require the owner's interaction and App client secret. The SignalR probe exercised anonymous negotiation. Model variant and reasoning selection require manual confirmation.
