import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { actionError, api, type Intent, type User } from './api'
import { Badge } from './components/ui'
import { useUi } from './store'

function useWorkspace(user: User) { const selected = useUi((state) => state.workspaceId); return user.workspaces.find((item) => item.id === selected) ?? user.workspaces[0] }

export default function Intents({ user }: { user: User }) {
  const active = useWorkspace(user)
  const cache = useQueryClient()
  const repos = useQuery({ queryKey: ['repositories', active?.id], queryFn: () => api.repositories(active!.id), enabled: !!active })
  const [params, setParams] = useSearchParams()
  const id = repos.data?.items.find(item => item.id === params.get('repositoryId'))?.id ?? repos.data?.items[0]?.id ?? ''
  const reviewer = active.role === 'Owner' || active.role === 'Reviewer'
  const list = useQuery({ queryKey: ['intents', active?.id, id], queryFn: () => api.intents(active!.id, id), enabled: !!active && !!id })
  const pulls = useQuery({ queryKey: ['pulls', active?.id, id], queryFn: () => api.pulls(active!.id, id), enabled: !!active && !!id })
  const [selectedPull, setSelectedPull] = useState<Record<string, string>>({})
  const refresh = async () => {
    await Promise.all(['intents','intent','pull','analyses','summary','trends'].map(key =>
      cache.invalidateQueries({queryKey:[key,active.id]})))
  }
  const activate = useMutation({ mutationFn: (intentId: string) => api.activateIntent(active!.id, intentId), onSuccess: refresh })
  const complete = useMutation({ mutationFn: (intentId: string) => api.completeIntent(active!.id, intentId), onSuccess: refresh })
  const linkPull = useMutation({ mutationFn: ({ intentId, pullRequestId }: { intentId: string; pullRequestId: string }) => api.linkIntentPull(active!.id, intentId, pullRequestId), onSuccess: refresh })
  const archive = useMutation({mutationFn:(intentId:string)=>api.archiveIntent(active.id,intentId),onSuccess:refresh})
  const error = archive.error ?? activate.error ?? complete.error ?? linkPull.error
  return <div className="page"><header className="page-heading"><div><small>INTENTLOCK</small><h1>Development intents</h1><p>Versioned change intent and test requirements for connected repositories.</p></div>{id && <Link className="button primary" to={'/app/intents/new?repositoryId='+id}>Register intent</Link>}</header>
    {repos.data?.items.length ? <label className="filter">Repository<select aria-label="Repository" value={id} onChange={(event) => setParams({repositoryId:event.target.value})}>{repos.data.items.map((repo) => <option key={repo.id} value={repo.id}>{repo.fullName}</option>)}</select></label> : null}
    <section className="panel">{repos.isError ? <p role="alert">Could not load repositories.</p> : !repos.isPending && !id ? <Link className="button primary" to="/app/repositories">Connect a repository</Link> : list.isPending ? <p role="status">Loading intent versions…</p> : list.isError ? <p className="missing">Intent versions are unavailable for this repository.</p> : list.data?.length ? list.data.map((intent: Intent) => <article className="intent-row" key={intent.id}>
      <div className="list-row"><Badge>{intent.status}</Badge><b>{intent.title}</b><small>v{intent.version} · {intent.targetBranch}</small>{intent.pullRequestId && <small>Pull request linked</small>}<code>{intent.definition?.allowedPaths.join(', ')}</code>{['Draft','Active'].includes(intent.status) && !list.data?.some(row=>row.intentId===intent.intentId && row.version>intent.version && row.status==="Draft") && (reviewer || intent.createdBy===user.id) && <Link className="button outline small" to={'/app/intents/' + intent.id + '/edit'}>Edit version</Link>}{reviewer && intent.pullRequestId && intent.status === 'Draft' && <button className="button primary small" disabled={activate.isPending} onClick={() => { if (window.confirm(`Activate intent “${intent.title}” v${intent.version} for enforceable pull request checks?`)) activate.mutate(intent.id) }}>Activate</button>}{reviewer && intent.status === 'Active' && <button className="button outline small" disabled={complete.isPending} onClick={() => { if (window.confirm(`Mark intent “${intent.title}” v${intent.version} as complete?`)) complete.mutate(intent.id) }}>Complete</button>}{intent.status === 'Draft' && !intent.pullRequestId && <small className="hint">Link an open pull request to activate this intent.</small>}{intent.status === 'Draft' && intent.pullRequestId && !reviewer && <small className="hint">A reviewer or owner activates this intent.</small>}</div>
      <details><summary>Review version {intent.version}</summary>
        <p>{intent.description}</p>
        {pulls.data?.filter(p=>p.id===intent.pullRequestId).map(p=><a className="text-link" key={p.id} href={'https://github.com/'+repos.data?.items.find(r=>r.id===id)?.fullName+'/pull/'+p.number} rel="noreferrer" target="_blank">Review #{p.number} · {p.title} ↗</a>)}
        {intent.issueNumber && <p>GitHub issue #{intent.issueNumber}</p>}
        <p>Expected · {intent.definition?.expectedBehaviour || 'Not specified'}</p>
        <p>Preserve · {intent.definition?.preserveBehaviour || 'Not specified'}</p>
        <p>Protected · {intent.definition?.protectedPaths?.join(', ') || 'None'}</p>
        {intent.definition?.protectedContracts?.map((c,i)=><p key={i}>{c.method} {c.selector} · {c.path}</p>)}
        {intent.definition?.requiredTests?.map((t,i)=><p key={i}>{t.job} · {t.workflowPath} · <code>{t.recipeSha256}</code> {t.artifactName}</p>)}
        {intent.approvedAt && <p>Approved {new Date(intent.approvedAt).toLocaleString()}</p>}
        {['Draft','Completed','Cancelled'].includes(intent.status) && (reviewer || intent.createdBy===user.id) &&
          <button className="button outline small" disabled={archive.isPending} onClick={()=>{if(window.confirm('Archive this version? It will become read-only.'))archive.mutate(intent.id)}}>Archive</button>}
      </details>
      {intent.status === 'Draft' && !intent.pullRequestId && (reviewer || intent.createdBy === user.id) && pulls.isSuccess && !pulls.data.length ? <p className="hint">No open pull requests are tracked for this repository yet. <Link className="text-link inline" to="/app/pull-requests">Sync pull requests</Link> to link one.</p> : null}
      {intent.status==='Draft' && (reviewer || intent.createdBy===user.id) && !intent.pullRequestId && pulls.data?.length ? <div className="intent-link"><label>Link pull request<select aria-label={'Pull request for ' + intent.title} value={selectedPull[intent.id] ?? ''} onChange={(event) => setSelectedPull((current) => ({ ...current, [intent.id]: event.target.value }))}><option value="">Choose pull request</option>{pulls.data.map((pull) => <option key={pull.id} value={pull.id}>#{pull.number} · {pull.title}</option>)}</select></label><button className="button outline small" disabled={!selectedPull[intent.id] || linkPull.isPending} onClick={() => linkPull.mutate({ intentId: intent.id, pullRequestId: selectedPull[intent.id] })}>Link</button></div> : null}
    </article>) : <div className="empty"><b>No development intents</b><small>Create a draft, then activate the reviewed version to enable enforceable checks.</small></div>}</section>
    {(archive.isError || activate.isError || complete.isError || linkPull.isError) && <p className="field-error">{actionError(error,'The intent change could not be saved. Check workspace role and repository access.')}</p>}
  </div>
}
