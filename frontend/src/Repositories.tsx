import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { ArrowRight, Check, Plus } from 'lucide-react'
import { api, actionError, ApiError, type Repository, type User } from './api'
import { Badge } from './components/ui'
import { useUi } from './store'

function useWorkspace(user: User) { const selected = useUi((state) => state.workspaceId); return user.workspaces.find((item) => item.id === selected) ?? user.workspaces[0] ?? { id: '', name: 'Workspace', role: 'Member' } }
function Empty({ title, text }: { title: string; text: string }) { return <div className="empty"><b>{title}</b><small>{text}</small></div> }
function Missing({ text }: { text: string }) { return <p className="missing">{text}</p> }
function RepoCards({ repos, loading, error }: { repos: Repository[]; loading: boolean; error: boolean }) {
  if (loading) return <p role="status">Loading connected repositories…</p>
  if (error) return <Missing text="Repository list is unavailable. Check your workspace access and try again."/>
  if (!repos.length) return <Empty title="No connected repositories" text="Install the GitHub App and connect a repository below."/>
  return <div className="repo-grid">{repos.map((repo) => <Link className="repo-card" to={'/app/repositories/' + repo.id} key={repo.id}><span><Badge>{repo.status}</Badge><b>{repo.fullName}</b></span><small>Default branch · {repo.defaultBranch}</small><ArrowRight size={16}/></Link>)}</div>
}

export default function Repositories({ user }: { user: User }) {
  const active = useWorkspace(user)
  const cache = useQueryClient()
  const repos = useQuery({ queryKey: ['repositories', active.id], queryFn: () => api.repositories(active.id) })
  const owner = active.role === "Owner"
  const installations = useQuery({ queryKey: ['installations', active.id], queryFn: () => api.installations(active.id), enabled:owner })
  const [params, setParams] = useSearchParams()
  const mode = params.get('github')
  const begin = useMutation({mutationFn: () => api.startClaim(active.id), onSuccess: result => location.assign(result.url)})
  const choices = useQuery({queryKey:['claim-options',active.id], queryFn:()=>api.claimChoices(active.id), enabled:owner && mode==='claim', retry:false})
  const bind = useMutation({
    mutationFn: (id:number) => api.claim(active.id,id),
    onSuccess: async () => {
      cache.removeQueries({queryKey:['claim-options',active.id]})
      await cache.invalidateQueries({queryKey:['installations',active.id]})
      setParams({github:'connected'}, {replace:true})
    },
  })
  const [installationId, setInstallationId] = useState('')
  const installation = installations.data?.find(i=>i.id===installationId && !i.suspended)?.id ?? installations.data?.find(i=>!i.suspended)?.id ?? ''
  const available = useQuery({ queryKey: ['installation-repositories', active.id, installation], queryFn: () => api.installationRepositories(active.id, installation), enabled: !!installation })
  const install = useMutation({ mutationFn: () => api.installUrl(active.id), onSuccess: (result) => location.assign(result.url) })
  const connect = useMutation({
    mutationKey: ['connect', active.id, installation],
    mutationFn: (repositoryId: number) => api.connectRepository(active.id, installation, repositoryId),
    onSuccess: async (repository) => {
      cache.setQueryData(['repository', active.id, repository.id], repository)
      await cache.invalidateQueries({ queryKey: ['repositories', active.id] })
    },
  })
  const connectedNames = new Set(repos.data?.items.map((repo) => repo.fullName.toLowerCase()) ?? [])
  return <div className="page"><header className="page-heading"><div><small>REPOSITORIES</small><h1>Connected repositories</h1><p>Choose only repositories authorized by your GitHub App installation.</p></div>{owner && <button className="button primary" disabled={install.isPending} onClick={() => install.mutate()}><Plus size={15}/> Install GitHub App</button>}</header>
    {owner && <button className="button outline" disabled={begin.isPending} onClick={()=>begin.mutate()}>Link an existing installation</button>}
    {begin.isError && <p role="alert">{actionError(begin.error,'Could not start installation linking.')}</p>}
    {mode==='connected' && <p role="status">GitHub installation linked. Choose a repository below.</p>}
    {owner && mode==='claim' && <section className="panel"><h2>Link an existing installation</h2>
      {choices.isPending ? <p role="status">Loading installations…</p> : choices.isError ?
        <p role="alert">{actionError(choices.error,'Could not list installations.')}</p> :
        choices.data?.length ? choices.data.map(item=><button className="button outline" key={item.id}
          disabled={bind.isPending} onClick={()=>bind.mutate(item.id)}>Link {item.login}</button>) :
        <p>No accessible installations found for this GitHub account.</p>}
      {bind.isError && <p role="alert">{actionError(bind.error,'Installation could not be linked.')}</p>}
    </section>}
    {install.isError && <Missing text={install.error instanceof ApiError && install.error.status === 403
      ? 'Installation denied. Sign in again as a workspace owner and retry.'
      : 'Could not start GitHub App installation. Please try again.'}/>}
    <section className="panel"><h2>Connected</h2><RepoCards repos={repos.data?.items ?? []} loading={repos.isPending} error={repos.isError}/></section>
    {owner ? <section className="panel"><div className="panel-title"><div><h2>Select authorized repositories</h2><p>Repository access is verified by the server against the installation.</p></div></div>
      {installations.isError ? <Missing text="GitHub installations are unavailable for this workspace."/> : installations.isPending ? <p role="status">Loading GitHub installations…</p> : !installations.data?.length ? <Empty title="No GitHub App installation found" text="Install DevShield for an organization or personal account, then return here."/> : <>
        <label className="filter">Installation<select aria-label="GitHub installation" value={installation} onChange={(event) => setInstallationId(event.target.value)}>{installations.data.map((item) => <option key={item.id} value={item.id} disabled={item.suspended}>{item.accountLogin}{item.suspended ? ' · suspended' : ''}</option>)}</select></label>
        {!installation ? <Missing text="GitHub suspended access to these installations."/> : available.isError ? <Missing text="Authorized repositories could not be loaded. The installation may have been revoked."/> : available.isPending ? <p role="status">Loading authorized repositories…</p> : available.data?.length ? available.data.map(item => {
          const connected = connectedNames.has(item.fullName.toLowerCase())
          const busy = connect.isPending && connect.variables === item.id
          return <div className="list-row" key={item.id}>
            <Badge>{item.private ? 'Private' : 'Public'}</Badge><b>{item.fullName}</b><small>{item.defaultBranch}</small>
            {connected && <Badge>Connected</Badge>}
            <button className="button outline small" disabled={connect.isPending || !repos.isSuccess} onClick={() => connect.mutate(item.id)}>
              <Check size={14} aria-hidden="true"/> {busy ? 'Verifying…' : connected ? 'Refresh connection' : 'Connect'}
            </button>
          </div>
        }) : <Empty title="No repositories available" text="Grant repository access to the DevShield GitHub App and refresh this page."/>}
        {connect.isSuccess && <p role="status">GitHub connection verified for {connect.data.fullName}.</p>}
        {connect.isError && <p role="alert">{actionError(connect.error,"Could not connect this repository.")}</p>}
      </>}
    </section> : <p>Ask a workspace owner to connect another repository.</p>}
  </div>
}
