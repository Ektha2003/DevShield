export type Page<T> = { items: T[]; nextCursor: string | null }
export type Workspace = { id: string; name: string; role: string }
export type User = { id: string; login: string; displayName: string | null; workspaces: Workspace[] }
export type Repository = { id: string; fullName: string; defaultBranch: string; status: string }
export type Installation = { id: string; gitHubId: number; accountLogin: string; suspended: boolean }
export type InstallationRepository = { id: number; fullName: string; defaultBranch: string; private: boolean }
export type Summary = { total: number; queued: number; running: number; partial: number; failed: number; cancelled: number; low: number; medium: number; high: number; critical: number }
export type Day = { day: string; total: number; high: number; critical: number; incomplete: number }
export type Pull = { id: string; number: number; title: string; targetBranch: string | null; headSha: string }
export type Analysis = { id: string; repositoryId: string; pullRequestId: string; baseSha: string; headSha: string; status: string; progress: number; riskLevel: string | null; summary: { risk: { level: string; confirmed: number; potential: number; informational: number; incomplete: number; requiredVerificationComplete: boolean; requiredVerificationPassed: boolean; reasons: { category: string; count: number; level: string; explanation: string }[] }; intentStatus: string; impactStatus: string; coverage: string[] } | null; checkState: string | null; createdAtUtc: string }
export type Finding = { id: string; analysisId: string; engine: string; rule: string; category: string; severity: string; confidence: string; path: string | null; line: number | null; summary: string; evidence: string | null; remediation: string | null; detectionStatus: string | null }
export type Intent = { id: string; intentId: string; repositoryId: string; pullRequestId?: string | null; issueNumber?: number | null; title: string; description: string; targetBranch: string; version: number; status: string; definition: { allowedPaths: string[]; protectedPaths?: string[]; protectedContracts?: { type: string; path?: string; method?: string; selector?: string }[]; requiredTests?: { workflowId: number; workflowPath: string; recipeSha256: string; job: string; artifactName?: string | null }[] } | null }
export type Rule = { id: string; ruleId: string; policyVersion: number; title: string; rule: { type: string; severity: string; path?: string; selector?: string; method?: string; assertion?: string; expected?: unknown; test?: { workflowId: number; workflowPath: string; recipeSha256: string; job: string; artifactName?: string | null } } }
export type RippleRun = { id: string; repositoryId: string; pullRequestId: string; status: string; baseSha: string; headSha: string; mergeBaseSha: string | null; supersededAtUtc: string | null }
export type ChangeSet<T> = { run: RippleRun; changes: T[]; coverage: string[] }
export type SourceChange = { kind: string; path: string; previousPath: string | null; symbol: string | null; line: number | null; explanation: string }
export type ApiChange = { kind: string; compatibility: string; path: string; method: string | null; route: string | null; element: string; explanation: string; previousPath?: string | null }
export type SchemaChange = { operation: string; path: string; line: number; schema: string | null; table: string | null; column: string | null; newName: string | null; oldType: string | null; newType: string | null; oldNullable: boolean | null; newNullable: boolean | null; confidence: string; explanation: string }
export type Scan = { id: string; commitSha: string; defaultBranch: string | null; status: string; createdAtUtc: string; progress: number }
export type Impact = { run: RippleRun; changes: SourceChange[]; coverage: string[]; affectedRepositories: string[]; affectedProjects: string[]; paths: { rootId: string; nodeId: string; distance: number; confidence: string; steps: { sourceId: string; targetId: string; kind: string; confidence: string; explanation: string }[] }[]; truncated: boolean }
export type RippleGraph = { nodes: { id: string; repositoryId: string; commit: string; side: string; kind: string; label: string; path: string | null; project: string | null }[]; edges: { sourceId: string; targetId: string; kind: string; confidence: string; explanation: string }[]; paths: Impact['paths']; truncated: boolean }
export class ApiError extends Error { status: number; constructor(status: number, message: string) { super(message); this.status = status } }

async function raw<T>(path: string, init: RequestInit = {}, retry = true): Promise<T> {
  const method = (init.method ?? 'GET').toUpperCase()
  const headers = new Headers(init.headers)
  if (init.body) headers.set('Content-Type', 'application/json')
  if (method !== 'GET') headers.set('X-DevShield-CSRF', '1')
  const response = await fetch(path, { ...init, headers, credentials: 'include' })
  if (response.status === 401 && retry && !path.endsWith('/auth/refresh')) {
    const refreshed = await fetch('/api/v1/auth/refresh', { method: 'POST', credentials: 'include', headers: { 'X-DevShield-CSRF': '1' } })
    if (refreshed.ok) return raw<T>(path, init, false)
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
export const api = {
  me: () => get<User>('/api/v1/auth/me'),
  logout: () => post<void>('/api/v1/auth/logout'),
  repositories: (w: string) => get<Page<Repository>>('/api/v1/repositories?workspaceId=' + q(w)),
  repository: (w: string, id: string) => get<Repository>('/api/v1/repositories/' + q(id) + '?workspaceId=' + q(w)),
  installUrl: (w: string) => get<{ url: string }>('/api/v1/github/install-url?workspaceId=' + q(w)),
  installations: (w: string) => get<Installation[]>('/api/v1/github/installations?workspaceId=' + q(w)),
  installationRepositories: (w: string, id: string) => get<InstallationRepository[]>('/api/v1/github/installations/' + q(id) + '/repositories?workspaceId=' + q(w)),
  connectRepository: (workspaceId: string, installationId: string, githubRepositoryId: number) => post<Repository>('/api/v1/repositories', { workspaceId, installationId, githubRepositoryId }),
  scans: (w: string, id: string) => get<Page<Scan>>('/api/v1/repositories/' + q(id) + '/scans?workspaceId=' + q(w)),
  scan: (w: string, id: string) => post<Scan>('/api/v1/repositories/' + q(id) + '/scan?workspaceId=' + q(w)),
  files: (w: string, id: string) => get<Page<{id:string;path:string;kind:string;byteCount:number;blobSha:string}>>('/api/v1/repositories/' + q(id) + '/files?workspaceId=' + q(w)),
  endpoints: (w: string, id: string) => get<Page<{id:string;path:string;route:string;method:string;evidenceKind:string}>>('/api/v1/repositories/' + q(id) + '/endpoints?workspaceId=' + q(w)),
  pulls: (w: string, id: string) => get<Pull[]>('/api/v1/repositories/' + q(id) + '/pull-requests?workspaceId=' + q(w)),
  pullDetail: (w: string, id: string) => get<Pull & {baseSha:string;closedAtUtc:string|null;activeAnalysisId:string|null}>('/api/v1/pull-requests/' + q(id) + '?workspaceId=' + q(w)),
  analyze: (w: string, id: string) => post<Analysis>('/api/v1/pull-requests/' + q(id) + '/analyse?workspaceId=' + q(w)),
  summary: (w: string) => get<Summary>('/api/v1/dashboard/summary?workspaceId=' + q(w)),
  trends: (w: string) => get<Day[]>('/api/v1/dashboard/trends?workspaceId=' + q(w) + '&days=30'),
  analyses: (w: string, pageSize = 50) => get<Page<Analysis>>('/api/v1/analyses?workspaceId=' + q(w) + '&pageSize=' + pageSize),
  analysis: (w: string, id: string) => get<Analysis>('/api/v1/analyses/' + q(id) + '?workspaceId=' + q(w)),
  findings: (w: string, id: string) => get<Page<Finding>>('/api/v1/analyses/' + q(id) + '/findings?workspaceId=' + q(w)),
  regression: (w: string, id: string) => get<{headSha:string;required:{workflowId:number;job:string;artifactName:string|null;status:string;reason:string}[];verified:unknown[]}>('/api/v1/analyses/' + q(id) + '/regression-results?workspaceId=' + q(w)),
  impact: (w: string, id: string) => get<Impact>('/api/v1/analyses/' + q(id) + '/impact?workspaceId=' + q(w)),
  graph: (w: string, id: string) => get<{run:RippleRun;graph:RippleGraph}>('/api/v1/analyses/' + q(id) + '/dependency-graph?workspaceId=' + q(w)),
  apiChanges: (w: string, id: string) => get<ChangeSet<ApiChange>>('/api/v1/analyses/' + q(id) + '/api-changes?workspaceId=' + q(w)),
  schemaChanges: (w: string, id: string) => get<ChangeSet<SchemaChange>>('/api/v1/analyses/' + q(id) + '/schema-changes?workspaceId=' + q(w)),
  retry: (w: string, id: string) => post<Analysis>('/api/v1/analyses/' + q(id) + '/retry?workspaceId=' + q(w)),
  cancel: (w: string, id: string) => post<Analysis>('/api/v1/analyses/' + q(id) + '/cancel?workspaceId=' + q(w)),
  intents: (w: string, id: string) => get<Intent[]>('/api/v1/repositories/' + q(id) + '/intents?workspaceId=' + q(w)),
  createIntent: (w: string, id: string, body: unknown) => post<Intent>('/api/v1/repositories/' + q(id) + '/intents?workspaceId=' + q(w), body),
  intent: (w: string, id: string) => get<Intent>('/api/v1/intents/' + q(id) + '?workspaceId=' + q(w)),
  updateIntent: (w: string, id: string, body: unknown) => raw<Intent>('/api/v1/intents/' + q(id) + '?workspaceId=' + q(w), { method: 'PUT', body: JSON.stringify(body) }),
  activateIntent: (w: string, id: string) => post<Intent>('/api/v1/intents/' + q(id) + '/activate?workspaceId=' + q(w)),
  completeIntent: (w: string, id: string) => post<Intent>('/api/v1/intents/' + q(id) + '/complete?workspaceId=' + q(w)),
  linkIntentPull: (w: string, id: string, pullRequestId: string) => post<Intent>('/api/v1/intents/' + q(id) + '/link-pull-request?workspaceId=' + q(w), { pullRequestId }),
  rules: (w: string, id: string) => get<Rule[]>('/api/v1/repositories/' + q(id) + '/protection-rules?workspaceId=' + q(w)),
  createRule: (w: string, id: string, body: unknown) => post<Rule>('/api/v1/repositories/' + q(id) + '/protection-rules?workspaceId=' + q(w), body),
  updateRule: (w: string, id: string, body: unknown) => raw<Rule>('/api/v1/protection-rules/' + q(id) + '?workspaceId=' + q(w), { method: 'PUT', body: JSON.stringify(body) }),
  deleteRule: (w: string, id: string) => del<void>('/api/v1/protection-rules/' + q(id) + '?workspaceId=' + q(w)),
  disconnect: (w: string, id: string) => del<void>('/api/v1/repositories/' + q(id) + '?workspaceId=' + q(w)),
}
