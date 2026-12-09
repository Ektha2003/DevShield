# API specification

Use JSON under `/api/v1`. Repository routes use `/tenants/{tenantId}/repositories/{repoId}` beneath that prefix. IDs are UUIDs except GitHub PR numbers. Timestamps use UTC ISO 8601 and commit SHAs are immutable provider identifiers.

| Method and route | Contract |
| --- | --- |
| GET /auth/github | Start OAuth using single-use state and a validated local return URL. |
| GET /auth/github/callback | Exchange code server-side, establish session and redirect. |
| GET /session | Return user and memberships. |
| POST /auth/logout | Revoke session and clear cookie. |
| GET /tenants | List available tenants. |
| GET /tenants/{tenantId}/repositories | List authorized repositories. |
| POST /tenants/{tenantId}/installations | Owner associates an installation after validating GitHub authority and account identity. |
| GET /pulls | List repository pull requests. |
| GET /pulls/{number}/intent | Read latest and approved revisions. |
| POST /pulls/{number}/intent/revisions | Create revision with rationale and allowed path patterns. |
| POST /pulls/{number}/intent/revisions/{revisionId}/approval | Reviewer approves current revision with If-Match. |
| GET, PUT /policy | Read or replace policy. PUT requires reviewer permission and If-Match. |
| GET, PUT /consumer-mappings | List or replace producer mappings with operation key, consumer repository and entry path. PUT requires reviewer and access to both repositories. |
| POST /pulls/{number}/runs | Request analysis for current PR inputs. Return 202 and run location or existing run for the same input fingerprint. |
| GET /pulls/{number}/runs | List run summaries. |
| GET /runs/{runId} | Return revisions, timestamps, status, engine summaries, risk and completeness. |
| GET /runs/{runId}/findings | Filter by engine, severity or evidence class. |
| GET /runs/{runId}/graph | Return capped node/edge slices around a symbol or operation with continuation or truncation metadata. |
| POST /github/webhook | Global signed receiver, returns 202 after durable receipt and 200 on duplicate. |
| GET /health | Public minimal 200/503 response with no dependency details. |

Auth, session, tenant and webhook routes are global to the API prefix. Health is at the domain root. Lists return items and an opaque next cursor where applicable. Unauthorized resource lookups return 404 to avoid exposing repository existence. Use 401 for missing sessions, 403 for role denial on visible resources, 400 for validation, 412 for stale revisions and 428 for required missing preconditions. Return ProblemDetails with a correlation ID and field errors where applicable.

A finding includes ID, rule ID, engine, evidence class, severity, summary, revision, source locations and optional graph path. Run status is queued, running, completed or failed, with supersession tracked separately. SignalR at `/hubs/analysis` supports authorized run subscriptions and sends run ID and version on updates. The client reloads the run REST resource.
