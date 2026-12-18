export type Page<T> = { items: T[]; nextCursor: string | null }
export type Workspace = { id: string; name: string; role: string }
export type User = { id: string; login: string; displayName: string | null; workspaces: Workspace[] }
export type Repository = { id: string; fullName: string; defaultBranch: string; status: string }
export type Installation = { id: string; gitHubId: number; accountLogin: string; suspended: boolean }
export type InstallationRepository = { id: number; fullName: string; defaultBranch: string; private: boolean }
export type ConnectRepositoryRequest = { workspaceId: string; installationId: string; gitHubRepositoryId: number }
export type Summary = { total: number; queued: number; running: number; partial: number; failed: number; cancelled: number; low: number; medium: number; high: number; critical: number }
export type Day = { day: string; total: number; high: number; critical: number; incomplete: number }
export type Pull = { id: string; number: number; title: string; targetBranch: string | null; headSha: string }
export type FileCoverage = {
  inventory: { discovered: number; eligible: number; excluded: number; unsupported: number }
  analysed: number | null; failed: number; unread: number
  issues: { reason: string; path: string; line: number | null }[]
}
export type DeliveryReport = { lastSuccess: string | null; recent: {
  eventType: string; createdAtUtc: string; processedAtUtc: string | null; attempts: number
  nextAttemptAtUtc: string | null; failureCode: string | null
}[] }
export type Analysis = { repositoryFullName?: string | null; pullRequestNumber?: number | null; pullRequestTitle?: string | null; id: string; repositoryId: string; pullRequestId: string; baseSha: string; headSha: string; mergeBaseSha: string | null; status: string; progress: number; riskLevel: string | null; summary: { risk: { level: string; confirmed: number; potential: number; informational: number; incomplete: number; requiredVerificationComplete: boolean; requiredVerificationPassed: boolean; reasons: { category: string; count: number; level: string; explanation: string }[] }; intentStatus: string; regressionStatus?: string; impactStatus: string; coverage: string[]; baseFiles?: FileCoverage | null; headFiles?: FileCoverage | null; stages?: Record<string,string> | null } | null; checkState: string | null; checkConclusion?: string | null; createdAtUtc: string; finishedAtUtc: string | null; supersededAtUtc: string | null; intentVersionId: string | null; policyVersion: number }
export type Finding = { id: string; analysisId: string; engine: string; rule: string; category: string; severity: string; confidence: string; path: string | null; line: number | null; summary: string; evidence: string | null; remediation: string | null; detectionStatus: string | null; baseSha: string | null; headSha: string | null; overrideId: string | null }
export type TestSelector = { workflowId: number; workflowPath: string; recipeSha256: string; job: string; artifactName?: string | null }
export type IntentRuleSpec = { type: string; path?: string | null; selector?: string | null; method?: string | null; test?: TestSelector | null; assertion?: string | null; expected?: unknown; severity?: string; description?: string | null }
export type IntentSeverity = { scopeViolation: string; contractViolation: string; regressionFailure: string }
export type IntentOptions = {
  fullName: string; defaultBranch: string; branches: string[]; limitations: string[]
  pulls: { number: number; title: string; author: string | null; sourceBranch: string | null; targetBranch: string | null; status: string; eligible: boolean; headSha: string }[]
  workflows: { id: number; name: string; path: string; state: string }[]
}
export type IntentTree = { commitSha: string; files: string[]; contracts: { path: string; method: string; route: string }[]; limitations: string[] }
export type WorkflowBaseline = { commitSha: string; recipeSha256: string; jobs: string[]; artifactPrefixes: string[]; runId: number | null; limitation: string | null }
export type IntentDefinition = { expectedBehaviour?: string | null; preserveBehaviour?: string | null; allowedPaths: string[]; protectedPaths?: string[] | null; protectedContracts?: IntentRuleSpec[] | null; requiredTests?: TestSelector[] | null; behaviourAssertions?: IntentRuleSpec[] | null; severity?: IntentSeverity | null }
export type WriteIntent = { pullRequestNumber?: number; title: string; description: string; targetBranch: string; definition: IntentDefinition; pullRequestId?: string | null; issueNumber?: number | null }
export type WriteRule = { title: string; rule: IntentRuleSpec }
export type Intent = { id: string; intentId: string; repositoryId: string; pullRequestId?: string | null; issueNumber?: number | null; title: string; description: string; targetBranch: string; version: number; status: string; createdBy: string; approvedBy: string | null; approvedAt: string | null; definition: IntentDefinition | null }
export type Rule = { id: string; ruleId: string; policyVersion: number; title: string; rule: IntentRuleSpec }
export type RippleRun = { id: string; repositoryId: string; pullRequestId: string; status: string; baseSha: string; headSha: string; mergeBaseSha: string | null; supersededAtUtc: string | null }
export type ChangeSet<T> = { run: RippleRun; changes: T[]; coverage: string[] }
export type SourceChange = { kind: string; path: string; previousPath: string | null; symbol: string | null; line: number | null; explanation: string }
export type ApiChange = { kind: string; compatibility: string; path: string; method: string | null; route: string | null; element: string; explanation: string; previousPath?: string | null }
export type SchemaChange = { operation: string; path: string; line: number; schema: string | null; table: string | null; column: string | null; newName: string | null; oldType: string | null; newType: string | null; oldNullable: boolean | null; newNullable: boolean | null; confidence: string; explanation: string }
export type Scan = { id: string; commitSha: string; defaultBranch: string | null; status: string; createdAtUtc: string; startedAtUtc: string | null; finishedAtUtc: string | null; progress: number; coverageJson: string | null }
export type ScanInventory<T> = { scanId: string | null; page: Page<T> }
export type RegressionArtifact = { id: number; digest: string; total: number; passed: number; failed: number; skipped: number }
export type RegressionResult = { workflowId: number; runId: number; attempt: number; jobId: number; job: string; headSha: string; conclusion: string | null; artifact: RegressionArtifact | null }
export type RegressionReport = { headSha: string; required: { workflowId: number; job: string; artifactName: string | null; status: string; reason: string }[]; verified: RegressionResult[] }
export type Impact = { run: RippleRun; changes: SourceChange[]; coverage: string[]; affectedRepositories: string[]; affectedProjects: string[]; paths: { rootId: string; nodeId: string; distance: number; confidence: string; steps: { sourceId: string; targetId: string; kind: string; confidence: string; explanation: string }[] }[]; truncated: boolean }
export type RippleGraph = { nodes: { id: string; repositoryId: string; commit: string; side: string; kind: string; label: string; path: string | null; project: string | null }[]; edges: { sourceId: string; targetId: string; kind: string; confidence: string; explanation: string }[]; paths: Impact['paths']; truncated: boolean }
export class ApiError extends Error { status: number; constructor(status: number, message: string) { super(message); this.status = status } }

// Several dashboard requests can expire together. Rotate the cookie only once,
// including when an older request's 401 arrives after rotation has completed.
let sessionVersion = 0
let refreshing: Promise<void> | undefined
async function rotateIfExpired() {
  const rotate = () => raw<void>('/api/v1/auth/refresh', { method: 'POST' }, false)
  if (!navigator.locks) return rotate()
  // Tabs share HttpOnly cookies but not the in-memory promise. A second use
  // of the same refresh cookie revokes the entire session on the server.
  return navigator.locks.request('devshield-session-refresh', async () => {
    try {
      await raw<User>('/api/v1/auth/me', {}, false)
    } catch (error) {
      if (!(error instanceof ApiError && error.status === 401)) throw error
      await rotate()
    }
  })
}

function refreshSession() {
  refreshing ??= rotateIfExpired()
    .then(() => { sessionVersion++ })
    .finally(() => { refreshing = undefined })
  return refreshing
}

export function actionError(error: unknown, fallback: string) {
  if (!(error instanceof ApiError)) return fallback
  if (error.status === 429) return 'Too many requests. Wait a minute and try again.'
  if (error.status === 401) return 'Your session expired. Sign in again.'
  if ([0, 400, 403, 404, 409, 410, 503].includes(error.status) && error.message !== 'Request failed') return error.message
  return fallback
}

async function raw<T>(path: string, init: RequestInit = {}, retry = true): Promise<T> {
  const method = (init.method ?? 'GET').toUpperCase()
  const headers = new Headers(init.headers)
  if (init.body) headers.set('Content-Type', 'application/json')
  if (method !== 'GET') headers.set('X-DevShield-CSRF', '1')
  const version = sessionVersion
  let response: Response
  try {
    response = await fetch(path, { ...init, signal: init.signal ?? AbortSignal.timeout(60000), headers, credentials: 'include' })
  } catch {
    throw new ApiError(0, 'DevShield API is unreachable. Check your connection and retry.')
  }
  if (response.status === 401 && retry && !path.endsWith('/auth/refresh')) {
    if (sessionVersion === version) await refreshSession()
    return raw<T>(path, init, false)
  }
  if (!response.ok) {
    let detail = 'Request failed'
    try { const problem = await response.json(); detail = problem.detail ?? problem.title ?? detail } catch {}
    throw new ApiError(response.status, detail)
  }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}
const get = <T,>(path: string) => raw<T>(path)
const post = <T,>(path: string, body?: unknown) => raw<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) })
const del = <T,>(path: string) => raw<T>(path, { method: 'DELETE' })
const q = (value: string) => encodeURIComponent(value)
const next = (cursor?: string | null) => cursor ? '&cursor=' + q(cursor) : ''

async function repositories(w: string) {
  const path = '/api/v1/repositories?workspaceId=' + q(w) + '&pageSize=100'
  const items: Repository[] = []
  const seen = new Set<string>()
  let cursor: string | null = null
  do {
    const page: Page<Repository> = await get(path + next(cursor))
    items.push(...page.items)
    cursor = page.nextCursor
    if (cursor && seen.has(cursor)) throw new ApiError(502, 'Repository pagination did not advance.')
    if (cursor) seen.add(cursor)
  } while (cursor)
  return { items, nextCursor: null }
}

async function pulls(w: string, id: string) {
  const path = '/api/v1/repositories/' + q(id) + '/pull-requests?workspaceId=' + q(w) + '&pageSize=100'
  const items: Pull[] = []
  for (;;) {
    const before = items.at(-1)?.number
    const batch = await get<Pull[]>(path + (before ? '&before=' + before : ''))
    items.push(...batch)
    if (batch.length < 100) return items
    const last = batch.at(-1)?.number
    if (!last || (before !== undefined && last >= before)) throw new ApiError(502, 'Pull request pagination did not advance.')
  }
}
const discovery = (w:string, repo:string, part:string) => '/api/v1/repositories/'+q(repo)+'/intent-discovery/'+part+'?workspaceId='+q(w)
export const api = {
  intentOptions: (w:string, repo:string) => get<IntentOptions>(discovery(w,repo,'options')),
  intentTree: (w:string, repo:string, branch:string) => get<IntentTree>(discovery(w,repo,'tree')+'&branch='+q(branch)),
  intentChanges: (w:string, repo:string, number:number) => get<{baseSha:string;headSha:string;paths:string[];complete:boolean;limitation:string|null}>(discovery(w,repo,'changes')+'&number='+number),
  workflowBaseline: (w:string, repo:string, branch:string, id:number) => get<WorkflowBaseline>(discovery(w,repo,'workflow')+'&branch='+q(branch)+'&workflowId='+id),
  archiveIntent: (w:string, id:string) => post<Intent>('/api/v1/intents/'+q(id)+'/archive?workspaceId='+q(w)),
  me: () => get<User>('/api/v1/auth/me'),
  logout: () => post<void>('/api/v1/auth/logout'),
  repositories,
  repository: (w: string, id: string) => get<Repository>('/api/v1/repositories/' + q(id) + '?workspaceId=' + q(w)),
  // This GET creates an installation challenge and requires the same marker as writes.
  installUrl: (w: string) => raw<{ url: string }>('/api/v1/github/install-url?workspaceId=' + q(w), {
    headers: { 'X-DevShield-CSRF': '1' },
  }),
  startClaim: (w: string) => post<{url:string}>('/api/v1/github/claims/start?workspaceId='+q(w)),
  claimChoices: (w: string) => get<{id:number;login:string}[]>('/api/v1/github/claims?workspaceId='+q(w)),
  claim: (w: string, installation: number) => post<void>('/api/v1/github/claims/'+installation+'?workspaceId='+q(w)),
  installations: (w: string) => get<Installation[]>('/api/v1/github/installations?workspaceId=' + q(w)),
  installationRepositories: (w: string, id: string) => get<InstallationRepository[]>('/api/v1/github/installations/' + q(id) + '/repositories?workspaceId=' + q(w)),
  connectRepository: (workspaceId: string, installationId: string, gitHubRepositoryId: number) => post<Repository>('/api/v1/repositories', { workspaceId, installationId, gitHubRepositoryId } satisfies ConnectRepositoryRequest),
  scans: (w: string, id: string) => get<Page<Scan>>('/api/v1/repositories/' + q(id) + '/scans?workspaceId=' + q(w)),
  scan: (w: string, id: string) => post<Scan>('/api/v1/repositories/' + q(id) + '/scan?workspaceId=' + q(w)),
  files: (w: string, id: string, cursor?: string | null, scanId?: string | null) => get<ScanInventory<{id:string;path:string;kind:string;byteCount:number;blobSha:string}>>('/api/v1/repositories/' + q(id) + '/files?workspaceId=' + q(w) + next(cursor) + (scanId ? '&scanId=' + q(scanId) : '')),
  endpoints: (w: string, id: string, cursor?: string | null, scanId?: string | null) => get<ScanInventory<{id:string;path:string;route:string;method:string;evidenceKind:string}>>('/api/v1/repositories/' + q(id) + '/endpoints?workspaceId=' + q(w) + next(cursor) + (scanId ? '&scanId=' + q(scanId) : '')),
  webhooks: (w: string, id: string) => get<DeliveryReport>('/api/v1/repositories/' + q(id) + '/webhooks?workspaceId=' + q(w)),
  syncPulls: (w: string, id: string) => post<void>('/api/v1/repositories/' + q(id) + '/pull-requests/sync?workspaceId=' + q(w)),
  pulls,
  pullDetail: (w: string, id: string) => get<Pull & {baseSha:string;closedAtUtc:string|null;activeAnalysisId:string|null}>('/api/v1/pull-requests/' + q(id) + '?workspaceId=' + q(w)),
  analyze: (w: string, id: string) => post<Analysis>('/api/v1/pull-requests/' + q(id) + '/analyse?workspaceId=' + q(w)),
  summary: (w: string) => get<Summary>('/api/v1/dashboard/summary?workspaceId=' + q(w)),
  trends: (w: string) => get<Day[]>('/api/v1/dashboard/trends?workspaceId=' + q(w) + '&days=30'),
  analyses: (w: string, pageSize = 50, cursor?: string | null, includeSuperseded = false) => get<Page<Analysis>>('/api/v1/analyses?workspaceId=' + q(w) + '&pageSize=' + pageSize + next(cursor) + (includeSuperseded ? '&includeSuperseded=true' : '')),
  analysis: (w: string, id: string) => get<Analysis>('/api/v1/analyses/' + q(id) + '?workspaceId=' + q(w)),
  findings: (w: string, id: string, cursor?: string | null) => get<Page<Finding>>('/api/v1/analyses/' + q(id) + '/findings?workspaceId=' + q(w) + next(cursor)),
  regression: (w: string, id: string) => get<RegressionReport>('/api/v1/analyses/' + q(id) + '/regression-results?workspaceId=' + q(w)),
  impact: (w: string, id: string) => get<Impact>('/api/v1/analyses/' + q(id) + '/impact?workspaceId=' + q(w)),
  graph: (w: string, id: string) => get<{run:RippleRun;graph:RippleGraph}>('/api/v1/analyses/' + q(id) + '/dependency-graph?workspaceId=' + q(w)),
  apiChanges: (w: string, id: string) => get<ChangeSet<ApiChange>>('/api/v1/analyses/' + q(id) + '/api-changes?workspaceId=' + q(w)),
  schemaChanges: (w: string, id: string) => get<ChangeSet<SchemaChange>>('/api/v1/analyses/' + q(id) + '/schema-changes?workspaceId=' + q(w)),
  retry: (w: string, id: string) => post<Analysis>('/api/v1/analyses/' + q(id) + '/retry?workspaceId=' + q(w)),
  cancel: (w: string, id: string) => post<Analysis>('/api/v1/analyses/' + q(id) + '/cancel?workspaceId=' + q(w)),
  intents: (w: string, id: string) => get<Intent[]>('/api/v1/repositories/' + q(id) + '/intents?workspaceId=' + q(w)),
  createIntent: (w: string, id: string, body: WriteIntent) => post<Intent>('/api/v1/repositories/' + q(id) + '/intents?workspaceId=' + q(w), body),
  intent: (w: string, id: string) => get<Intent>('/api/v1/intents/' + q(id) + '?workspaceId=' + q(w)),
  updateIntent: (w: string, id: string, body: WriteIntent) => raw<Intent>('/api/v1/intents/' + q(id) + '?workspaceId=' + q(w), { method: 'PUT', body: JSON.stringify(body) }),
  activateIntent: (w: string, id: string) => post<Intent>('/api/v1/intents/' + q(id) + '/activate?workspaceId=' + q(w)),
  completeIntent: (w: string, id: string) => post<Intent>('/api/v1/intents/' + q(id) + '/complete?workspaceId=' + q(w)),
  linkIntentPull: (w: string, id: string, pullRequestId: string) => post<Intent>('/api/v1/intents/' + q(id) + '/link-pull-request?workspaceId=' + q(w), { pullRequestId }),
  rules: (w: string, id: string) => get<Rule[]>('/api/v1/repositories/' + q(id) + '/protection-rules?workspaceId=' + q(w)),
  createRule: (w: string, id: string, body: WriteRule) => post<Rule>('/api/v1/repositories/' + q(id) + '/protection-rules?workspaceId=' + q(w), body),
  updateRule: (w: string, id: string, body: WriteRule) => raw<Rule>('/api/v1/protection-rules/' + q(id) + '?workspaceId=' + q(w), { method: 'PUT', body: JSON.stringify(body) }),
  deleteRule: (w: string, id: string) => del<void>('/api/v1/protection-rules/' + q(id) + '?workspaceId=' + q(w)),
  disconnect: (w: string, id: string) => del<void>('/api/v1/repositories/' + q(id) + '?workspaceId=' + q(w)),
}
