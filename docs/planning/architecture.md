# Architecture diagrams

## System context

```mermaid
flowchart LR
    Dev[Developer and reviewer] --> DS[DevShield]
    Owner[Tenant owner] --> DS
    Dev --> GH[GitHub repositories and PRs]
    GH -->|Signed deliveries| DS
    DS -->|Repository reads and Check Runs| GH
    GH --> Runner[Isolated GitHub-hosted regression runner]
    Ops[Maintainer] -->|Release and recovery| DS
```

## Components

```mermaid
flowchart TD
    UI[React and TanStack Query] --> API[ASP.NET Core HTTP and SignalR]
    API --> App[Application orchestration and authorization]
    App --> Domain[Domain models and policy semantics]
    API --> Worker[Hangfire dispatcher and worker]
    Worker --> App
    Worker --> Anal[Analysis engines]
    Anal --> Domain
    Anal --> CS[Roslyn parser]
    Anal --> TS[Restricted TypeScript parser]
    App --> Infra[Infrastructure adapters]
    Infra --> PG[(PostgreSQL and Hangfire schema)]
    Infra --> GitHub[GitHub via Octokit.NET]
```

Arrows show runtime calls. Application defines ports implemented by Infrastructure and Analysis. The worker runs in the modular monolith, and parser execution must use restricted filesystem, process and network access. Confirm that boundary in a spike before enabling untrusted input.

## Database ER

```mermaid
erDiagram
    TENANT ||--o{ MEMBERSHIP : has
    APP_USER ||--o{ MEMBERSHIP : joins
    APP_USER ||--o{ SESSION : opens
    TENANT ||--o{ INSTALLATION : owns
    INSTALLATION ||--o{ REPOSITORY : exposes
    MEMBERSHIP ||--o{ REPOSITORY_GRANT : receives
    REPOSITORY ||--o{ REPOSITORY_GRANT : permits
    REPOSITORY ||--o{ PULL_REQUEST : contains
    PULL_REQUEST ||--o| INTENT : has
    INTENT ||--o{ INTENT_REVISION : versions
    REPOSITORY ||--o{ POLICY_REVISION : configures
    REPOSITORY ||--o{ GRAPH_SNAPSHOT : indexes
    GRAPH_SNAPSHOT ||--o{ GRAPH_NODE : contains
    GRAPH_SNAPSHOT ||--o{ GRAPH_EDGE : contains
    GRAPH_NODE ||--o{ GRAPH_EDGE : source
    GRAPH_NODE ||--o{ GRAPH_EDGE : target
    REPOSITORY ||--o{ CONSUMER_MAPPING : produces
    REPOSITORY ||--o{ CONSUMER_MAPPING : consumes
    WEBHOOK_DELIVERY ||--o{ PENDING_WORK : queues
    PULL_REQUEST ||--o{ ANALYSIS_RUN : evaluates
    ANALYSIS_RUN ||--o{ ENGINE_RESULT : contains
    ENGINE_RESULT ||--o{ FINDING : reports
    ANALYSIS_RUN ||--o{ TEST_EVIDENCE : cites
    REPOSITORY ||--o{ CHECK_PUBLICATION : owns
    CHECK_PUBLICATION ||--o{ ENGINE_RESULT : conveys
    TENANT ||--o{ AUDIT_EVENT : records
```

Use tenant-aware composite foreign keys and unique provider identities. Graph edges reference same-snapshot nodes. A run pins policy, optional intent, graph and workflow evidence revisions. The logical publication key is repository, head and engine. Shared-head PRs require a safe aggregate or an explicit incomplete block. Validate the latter in the merge-gate spike.

## GitHub App authentication sequence

```mermaid
sequenceDiagram
    actor O as Tenant owner
    participant D as DevShield API
    participant G as GitHub
    O->>D: Start user OAuth
    D-->>O: Redirect with single-use state
    O->>G: Authorize identity
    G-->>D: Browser callback with code and state
    D->>G: Redeem code and fetch numeric identity
    D-->>O: Issue revocable application session cookie
    O->>D: Start installation setup
    D-->>O: Redirect with setup state
    O->>G: Install App on selected repos
    G-->>D: Browser setup callback with installation hint
    D->>G: Verify App installation and actor authority
    D->>G: Sign app JWT and mint scoped installation token
    G-->>D: Expiring installation token
    D-->>O: Verified repo choices
```

OAuth identity, application session JWT, App JWT and installation token have distinct audiences or uses. Keep GitHub credentials server-side. Validate installation authority through GitHub, since callback parameters alone cannot establish it. [GitHub installation authentication](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/authenticating-as-a-github-app-installation)

## Pull request analysis sequence

```mermaid
sequenceDiagram
    actor U as Developer
    participant G as GitHub
    participant A as DevShield intake
    participant W as Analysis worker
    participant R as GitHub-hosted runner
    U->>G: Open or update PR
    G->>A: Signed PR event
    A-->>G: Acknowledge after durable intake
    W->>G: Resolve current PR and pin inputs
    W->>G: Start or reconcile check publications
    par IntentLock
        W->>W: Evaluate intent and configured rules
    and CodeRipple
        W->>W: Compare artifacts and trace impact
    end
    G->>R: Execute preconfigured test recipe
    R-->>G: Report jobs and tested revision
    W->>G: Verify trusted workflow evidence
    W->>W: Persist verdict, risk and completeness
    W->>G: Publish checks for current pinned head
    U->>A: View evidence and resolution actions
```

Use queued or in_progress while the App awaits evidence. A completed check carries the conclusion, and the Details URL leads to the authorized DevShield report. [GitHub Check Runs](https://docs.github.com/en/rest/checks/runs)

The proposed demo workflow is a same-repository pull_request workflow with a fixed exact-head checkout, least-privilege permissions, no DevShield or deployment credentials, and a GitHub-hosted job. Verification must establish the GitHub-selected recipe revision, match its blob to the pinned protected recipe, and correlate the event's PR and head to the run and required job. The merge-ref checkout default does not establish exact-head evidence. If the provider metadata and pinned recipe are insufficient to reconstruct the checkout target, the result remains incomplete. Day 2 verifies this design with real provider evidence before it becomes a release gate.

On a same-head input change, publish the new evaluation as queued or in progress and reconcile the provider's check state before accepting a new success. GitHub and DevShield updates are asynchronous. A previously successful result may remain visible until GitHub accepts the update. The Day 2 spike must establish whether updating an existing check or publishing a replacement gives the required outcome. Shared-head ambiguity must fail closed or be excluded from the enforced demo scope with explicit approval.

## Background job processing

```mermaid
sequenceDiagram
    participant A as Intake API
    participant P as PostgreSQL
    participant D as Dispatcher
    participant H as Hangfire
    participant W as Worker
    A->>P: Atomically write delivery and pending request
    D->>P: Claim due request with lease
    D->>H: Enqueue idempotent work reference
    H->>W: Execute reference
    W->>P: Claim run or reuse active state
    alt Successful analysis
        W->>P: Commit results and publication work
    else Retryable failure
        W->>P: Record next attempt and redacted reason
    else Terminal or capped failure
        W->>P: Persist incomplete verification
    end
    D->>P: Recover expired leases
```

Proposed retry schedule is 15 seconds, 60 seconds and 5 minutes with provider Retry-After respected. Keep one retry authority per work item. Durable write before acknowledgement and idempotent execution cover dispatcher and worker restarts.

## Frontend-to-backend integration

```mermaid
flowchart LR
    Browser[React browser app] -->|Same-origin session and requests| API[REST API]
    Browser -->|Secure cookie and hub subscription| Hub[SignalR hub]
    API --> Auth[Session, CSRF and repository authorization]
    Hub --> Auth
    Auth --> Store[(Canonical reports)]
    Hub -->|Run ID and version| Browser
    Browser -->|Invalidate query and refetch| API
```

Use TanStack Query for server data and Zustand for ephemeral UI state. React Hook Form and Zod handle form feedback. Reconnect and ambiguous delivery use a REST refresh.

## Deployment architecture

```mermaid
flowchart TD
    Client[Browser and GitHub webhooks] -->|HTTPS 443| N[Ubuntu host Nginx and Certbot]
    CI[Protected GitHub Actions] --> Registry[GHCR digest images]
    CI -->|Host-key-pinned SSH| Deploy[Release and one-shot migrator]
    Registry --> Deploy
    N -->|Root via loopback| FE[Frontend container]
    N -->|API, hubs and health via loopback| API[API and Hangfire container]
    API -->|Private data network| DB[(Persistent PostgreSQL)]
    Deploy --> DB
    DB --> Backup[Encrypted off-host backup]
```

Allow 80 for ACME and HTTPS redirect. Keep host SSH restricted, trust only the configured proxy, and keep Hangfire administration private. Verify migrations with the dedicated migrator role and use schema-compatible image rollback.
