import { CoverageDetails, WebhookHistory } from './VerificationDetails'
import { useEffect, useRef, useState } from 'react'
import { BrowserRouter, Link, NavLink, Navigate, Route, Routes, useLocation, useNavigate, useParams } from 'react-router-dom'
import { QueryClient, QueryClientProvider, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Activity, ArrowRight, Bell, Box, Check, ChevronLeft, CircleHelp, Code2, GitBranch, GitPullRequest, LayoutDashboard, LogOut, Menu, Network, Plus, Radar, RefreshCw, Search, Settings2, Shield, ShieldCheck, Sun } from 'lucide-react'
import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import '@xyflow/react/dist/style.css'
import IntentForm from './IntentForm'
import Repositories from './Repositories'
import Rules from './Rules'
import DependencyGraph from './DependencyGraph'
import Intents from './Intents'
import { actionError, api, ApiError, type Analysis, type Finding, type Impact, type Pull, type Repository, type User } from './api'
import { useUi } from './store'
import { Badge as StatusBadge } from './components/ui'
import './App.css'

const createQueryClient = () => new QueryClient({
  defaultOptions: { queries: {
    retry: (count, error) => count < 1 && !(error instanceof ApiError && error.status >= 400 && error.status < 500),
    staleTime: 20000,
  } },
})
function isRunning(status?: string) { return status === 'Queued' || status === 'Running' }
const links = [['/app','Overview',LayoutDashboard],['/app/repositories','Repositories',Box],['/app/pull-requests','Pull requests',GitPullRequest],['/app/analyses','Analysis history',Radar],['/app/intents','Intents',ShieldCheck],['/app/rules','Protection rules',Settings2]] as const
function useWorkspace(user:User){const selected=useUi(s=>s.workspaceId);return user.workspaces.find(w=>w.id===selected)||user.workspaces[0]}
function Load({text}:{text:string}){return <div className="loading" role="status"><i className="spinner"/>{text}</div>}
function Empty({title,text}:{title:string;text:string}){return <div className="empty"><Search size={20}/><b>{title}</b><small>{text}</small></div>}
function Missing({text='This information could not be loaded. Try again shortly.'}:{text?:string}){return <div className="missing"><CircleHelp size={16}/>{text}</div>}
// Turns API enum values such as `IncompleteVerification` into readable labels.
function humanize(value:string){const text=value.replace(/([a-z0-9])([A-Z])/g,'$1 $2').replace(/[_-]+/g,' ').toLowerCase();return text.charAt(0).toUpperCase()+text.slice(1)}
function Heading({tag,title,text,action}:{tag:string;title:string;text:string;action?:React.ReactNode}){return <div className="heading"><div><small className="eyebrow">{tag}</small><h1>{title}</h1><p>{text}</p></div>{action}</div>}
function Badge({children,tone='neutral'}:{children:React.ReactNode;tone?:string}) {
  return <StatusBadge tone={tone}>{children}</StatusBadge>
}
function ActivityMenu({workspace}:{workspace:string}){
  const [open,setOpen]=useState(false)
  const box=useRef<HTMLDivElement>(null)
  const recent=useQuery({queryKey:['analyses',workspace,'recent'],queryFn:()=>api.analyses(workspace,5),enabled:open})
  useEffect(()=>{
    if(!open)return
    const close=(event:MouseEvent|KeyboardEvent)=>{
      if(event instanceof KeyboardEvent?event.key==='Escape':!box.current?.contains(event.target as Node))setOpen(false)
    }
    document.addEventListener('mousedown',close)
    document.addEventListener('keydown',close)
    return ()=>{document.removeEventListener('mousedown',close);document.removeEventListener('keydown',close)}
  },[open])
  const items=recent.data?.items??[]
  return <div className="activity-menu" ref={box}>
    <button className="icon" aria-label="Recent activity" aria-haspopup="true" aria-expanded={open} onClick={()=>setOpen(!open)}><Bell/></button>
    {open&&<div className="activity-popover" role="region" aria-label="Recent activity">
      <b>Recent analyses</b>
      {recent.isPending?<Load text="Loading activity"/>:recent.isError?<Missing text="Recent activity could not be loaded."/>:items.length?
        items.map(a=><Link key={a.id} className="activity-item" to={'/app/analyses/'+a.id} onClick={()=>setOpen(false)}>
          <span>{a.repositoryFullName??'Repository'}{a.pullRequestNumber?' #'+a.pullRequestNumber:''}</span>
          {a.pullRequestTitle&&<small>{a.pullRequestTitle}</small>}
          <span className="activity-badges"><Badge tone={a.status}>{a.status}</Badge>{a.riskLevel&&<Badge tone={a.riskLevel}>{a.riskLevel} risk</Badge>}</span>
        </Link>):
        <Empty title="No activity yet" text="Analyses appear here after a pull request is processed."/>}
      <Link className="text-link" to="/app/analyses" onClick={()=>setOpen(false)}>View analysis history <ArrowRight size={14}/></Link>
    </div>}
  </div>
}
function Realtime(){
  const cache=useQueryClient()
  useEffect(()=>{
    const connection=new HubConnectionBuilder().withUrl('/hubs/analysis').withAutomaticReconnect().configureLogging(LogLevel.Warning).build()
    connection.on('AnalysisProgress',({workspaceId,analysisId,status})=>{
      void cache.invalidateQueries({queryKey:['analysis',workspaceId,analysisId]})
      if (!isRunning(status)) {
        for(const key of ['analyses','summary','trends','pull','graph'])
          void cache.invalidateQueries({queryKey:[key,workspaceId]})
      }
    })
    connection.on('RepositoryScanProgress',({workspaceId,repositoryId})=>{
      void cache.invalidateQueries({queryKey:['scans',workspaceId,repositoryId]})
    })
    connection.start().catch(()=>{})
    return ()=>{connection.stop().catch(()=>{})}
  },[cache])
  return null
}
function Shell({user,children}:{user:User;children:React.ReactNode}){const w=useWorkspace(user);const navigate=useNavigate();const [mobile,setMobile]=useState(false);const collapsed=useUi(s=>s.collapsed)&&!mobile;const toggle=useUi(s=>s.toggleSidebar);const light=useUi(s=>s.light);const cache=useQueryClient();const signout=useMutation({mutationFn:api.logout,onSuccess:()=>{cache.clear();navigate('/',{replace:true})}});return <div className={'app-shell shell '+(collapsed?'collapsed ':'')+(light?'theme-light':'theme-dark')}><Realtime/><aside className={'sidebar '+(mobile?'mobile-open':'')}><Link className="brand" to="/app"><span><Shield size={17}/></span>{!collapsed&&'devshield'}</Link><div className="workspace"><b>{w?.name.slice(0,1).toUpperCase()||'W'}</b>{!collapsed&&<span><strong>{w?.name||'Workspace'}</strong><small>{w?.role||'Member'}</small></span>}</div><small className="nav-label">WORKSPACE</small><nav className="side-nav">{links.map(([to,label,Icon])=><NavLink aria-label={label} onClick={()=>setMobile(false)} key={to} to={to} end={to==='/app'}><Icon size={18}/>{!collapsed&&label}</NavLink>)}</nav><div className="sidebar-bottom"><Link aria-label="Documentation" to="/docs"><CircleHelp size={17}/>{!collapsed&&'Documentation'}</Link><button aria-label={light?'Switch to dark theme':'Switch to light theme'} onClick={()=>useUi.getState().toggleTheme()}><Sun size={17}/>{!collapsed&&(light?'Switch to dark theme':'Switch to light theme')}</button><button aria-label="Sign out" disabled={signout.isPending} onClick={()=>signout.mutate()}><LogOut size={17}/>{!collapsed&&'Sign out'}</button></div></aside>{mobile&&<button className="scrim" aria-label="Close menu" onClick={()=>setMobile(false)}/>}<main className="main"><header className="topbar"><button className="icon mobile-menu" aria-label="Open navigation" onClick={()=>setMobile(true)}><Menu/></button><button className={'icon desktop collapse-toggle'+(collapsed?' is-collapsed':'')} aria-label={collapsed?'Expand navigation':'Collapse navigation'} aria-expanded={!collapsed} onClick={toggle}><ChevronLeft/></button><label className="workspace-picker"><span className="sr-only">Workspace</span><select aria-label="Workspace" value={w?.id||""} onChange={e=>{useUi.getState().selectWorkspace(e.target.value);navigate("/app",{replace:true})}}>{user.workspaces.map(item=><option key={item.id} value={item.id}>{item.name}</option>)}</select></label><div><ActivityMenu workspace={w.id}/><i className="avatar">{user.login.slice(0,1).toUpperCase()}</i>{user.login}</div></header>{signout.isError&&<p role="alert" className="field-error">Sign out failed. Try again.</p>}{children}</main></div>}
function Landing(){const me=useQuery({queryKey:['me'],queryFn:api.me,retry:false});return <div className="landing"><header className="landing-nav"><Link to="/" className="brand"><span><Shield size={18}/></span>devshield</Link><nav><a href="#engines">Engines</a><a href="#workflow">Workflow</a><a href="#security">Security</a><Link to="/docs">Docs</Link></nav>{me.data?<Link className="button outline" to="/app">Open workspace <ArrowRight size={15}/></Link>:<a className="button outline" href="/api/v1/auth/github">Sign in with GitHub <ArrowRight size={15}/></a>}</header><section className="hero"><div className="hero-copy"><small className="eyebrow">CHANGE INTELLIGENCE FOR ENGINEERING TEAMS</small><h1>Ship changes<br/><em>with confidence.</em></h1><p>See whether a pull request matches its approved intent and what it may affect downstream. Evidence first, on every change.</p>{me.data?<Link className="button primary" to="/app">Go to dashboard <ArrowRight size={16}/></Link>:<a className="button primary" href="/api/v1/auth/github">Continue with GitHub <ArrowRight size={16}/></a>}<small className="privacy"><ShieldCheck size={15}/> Repository tests run on isolated GitHub-hosted runners.</small></div><section className="preview"><div className="preview-top">Illustrative demo · pull request #284 · checkout-api <Badge tone="High">High risk</Badge></div><div className="preview-body"><b><ShieldCheck/> Change analysis</b><small>Completed · head 6c8a1f3</small><div className="risk-summary">Combined risk <strong>High</strong><small>2 findings · 1 verification gap</small></div><article><i className="red-dot"/><span><b>Protected path changed</b><small>src/Payments/PaymentService.cs · line 42</small></span></article><article><i className="amber-dot"/><span><b>Downstream API impact</b><small>POST /api/checkout · 2 supported paths</small></span></article><code>IntentLock · scope check failed</code><code>CodeRipple · 2 impact paths</code></div></section></section><section className="tech"><span>Built for your stack</span><b>.NET</b><b>TypeScript</b><b>React</b><b>GitHub</b><b>OpenAPI</b><b>PostgreSQL</b></section><section id="engines" className="marketing"><small className="eyebrow">TWO ENGINES. ONE REVIEW.</small><h2>Know what changed.<br/>Know what it touches.</h2><div className="engine-grid"><article><ShieldCheck/><h3>IntentLock</h3><p>Compare changes against approved scope, protected files, API contracts and trusted regression evidence.</p><ul><li>Versioned intent and policy</li><li>Confirmed, potential and unknown findings</li><li>Evidence pinned to exact commits</li></ul></article><article><Network/><h3>CodeRipple</h3><p>Trace supported code and API relationships to show which projects and consumers a change may affect.</p><ul><li>Roslyn and TypeScript indexing</li><li>OpenAPI and EF migration checks</li><li>Bounded impact paths and limitations</li></ul></article></div></section><section id="workflow" className="marketing"><small className="eyebrow">A CLEAR REVIEW LOOP</small><h2>From intention to impact.</h2><div className="steps">{[['01','Connect','Install the GitHub App.'],['02','Define intent','Approve scope and required tests.'],['03','Analyze','Review evidence for each pull request.'],['04','Resolve','Inspect risk and configure required checks.']].map(x=><article key={x[0]}><i>{x[0]}</i><b>{x[1]}</b><span>{x[2]}</span></article>)}</div></section><section id="security" className="security"><div><small className="eyebrow">SECURITY BY DESIGN</small><h2>Your source stays yours.</h2><p>Scoped GitHub App access, revisioned analysis evidence, and no repository test execution on the production server.</p></div><div><p><ShieldCheck/> Scoped repository access</p><p><Activity/> Isolated hosted test runners</p><p><CircleHelp/> Explicit unsupported and incomplete states</p></div></section><footer className="landing-footer"><Link className="brand" to="/"><span><Shield size={17}/></span>devshield</Link><span>Software change intelligence with evidence.</span><Link to="/docs">Documentation</Link></footer></div>}
function Dashboard({user}:{user:User}){const w=useWorkspace(user);const s=useQuery({queryKey:['summary',w.id],queryFn:()=>api.summary(w.id)});const t=useQuery({queryKey:['trends',w.id],queryFn:()=>api.trends(w.id)});const a=useQuery({queryKey:['analyses',w.id,8],queryFn:()=>api.analyses(w.id,8)});const r=useQuery({queryKey:['repositories',w.id],queryFn:()=>api.repositories(w.id)});return <div className="page"><Heading tag="OVERVIEW" title="Change intelligence" text="Review pull request risk and evidence across connected repositories." action={<Link className="button primary" to="/app/repositories"><Plus size={15}/> Connect repository</Link>}/>{r.data&&!r.data.items.length&&<section className="panel getting-started"><div><h2>Getting started</h2><p>Connect GitHub and your first repository, then analyze a pull request.</p></div><Link className="button primary" to="/app/onboarding">Open the setup guide <ArrowRight size={15}/></Link></section>}{s.isError&&<Missing text="The dashboard summary could not be loaded."/>}<div className="metrics">{[['Repositories',r.data?.items.length],['Analysis runs',s.data?.total],['High risk',s.data?.high],['Critical risk',s.data?.critical]].map(x=><article key={x[0]}><small>{x[0]}</small><b>{x[1]??'—'}</b><span>Current workspace</span></article>)}</div><div className="two-panels"><section className="panel"><h2>Analysis activity</h2><p>Daily runs · 30 days</p>{t.isPending?<Load text="Loading trends"/>:t.isError?<Missing/>:t.data.length?<ResponsiveContainer width="100%" height={220}><AreaChart data={t.data}><CartesianGrid stroke="var(--line)" vertical={false}/><XAxis dataKey="day" tickFormatter={v=>String(v).slice(5)}/><YAxis allowDecimals={false}/><Tooltip/><Area dataKey="total" stroke="#7774ff" fill="#7774ff55"/></AreaChart></ResponsiveContainer>:<Empty title="No activity yet" text="Completed runs will appear here."/>}</section><section className="panel"><h2>Risk distribution</h2><p>Explainable severity levels</p>{s.isPending?<Load text="Loading risk distribution"/>:s.data?[["Critical",s.data.critical],['High',s.data.high],['Medium',s.data.medium],['Low',s.data.low]].map(x=><div className="risk-row" key={x[0]}><span>{x[0]}</span><b>{x[1]}</b></div>):<Missing/>}</section></div><section className="panel"><div className="panel-title"><div><h2>Recent analysis</h2><p>Revision-pinned reports from both engines</p></div><Link to="/app/analyses">All reports <ArrowRight size={14}/></Link></div><AnalysisRows items={a.data?.items??[]} loading={a.isPending} error={a.isError}/></section><section className="panel"><div className="panel-title"><h2>Repositories</h2><Link to="/app/repositories">Manage <ArrowRight size={14}/></Link></div><RepoCards repos={r.data?.items??[]} loading={r.isPending} error={r.isError}/></section></div>}
function RepoCards({repos,loading,error}:{repos:Repository[];loading:boolean;error:boolean}){if(loading)return <Load text="Loading repositories"/>;if(error)return <Missing/>;return repos.length?<div className="repo-grid">{repos.map(r=><Link className="repo-card" to={'/app/repositories/'+r.id} key={r.id}><Code2/><Badge tone={r.status}>{r.status}</Badge><b>{r.fullName}</b><small><GitBranch size={13}/>{r.defaultBranch}</small><span>Open repository <ArrowRight size={14}/></span></Link>)}</div>:<Empty title="No repositories connected" text="Install the GitHub App to connect your first repository."/>}
function RepositoryDetail({user}:{user:User}){
  const w=useWorkspace(user)
  const {id=''}=useParams()
  const cache=useQueryClient()
  const navigate=useNavigate()
  const r=useQuery({queryKey:['repository',w.id,id],queryFn:()=>api.repository(w.id,id)})
  const scans=useQuery({
    queryKey:['scans',w.id,id], queryFn:()=>api.scans(w.id,id),
    refetchInterval:query=>query.state.data?.items.some(scan=>isRunning(scan.status))?4000:false,
  })
  const snapshot=scans.data?.items.find(scan=>['Completed','Partial'].includes(scan.status))?.id
  const files=useInfiniteQuery({
    queryKey:['files',w.id,id,snapshot],initialPageParam:null as string|null,enabled:!!r.data && scans.isSuccess,
    queryFn:({pageParam})=>api.files(w.id,id,pageParam,snapshot),getNextPageParam:p=>p.page.nextCursor,
  })
  const endpoints=useInfiniteQuery({
    queryKey:['endpoints',w.id,id,snapshot],initialPageParam:null as string|null,enabled:!!r.data && scans.isSuccess,
    queryFn:({pageParam})=>api.endpoints(w.id,id,pageParam,snapshot),getNextPageParam:p=>p.page.nextCursor,
  })
  const scan=useMutation({mutationFn:()=>api.scan(w.id,id),onSuccess:()=>cache.invalidateQueries({queryKey:['scans',w.id,id]})})
  const disconnect=useMutation({mutationFn:()=>api.disconnect(w.id,id),onSuccess:async()=>{
    await cache.invalidateQueries({queryKey:['repositories',w.id]})
    navigate('/app/repositories')
  }})
  if(r.isPending)return <Load text="Loading repository"/>
  if(!r.data || r.isError)return <Missing text="Repository unavailable in this workspace."/>
  return <div className="page">
    <Heading tag="REPOSITORY" title={r.data.fullName} text={'Default branch · '+r.data.defaultBranch} action={<>
      <button className="button primary" disabled={scan.isPending} onClick={()=>scan.mutate()}><RefreshCw size={15}/> {scan.isPending?'Requesting scan…':'Scan'}</button>
      {w.role==='Owner'&&<button className="button outline small" disabled={disconnect.isPending} onClick={()=>{
        if(window.confirm('Disconnect this repository from the workspace?'))disconnect.mutate()
      }}>Disconnect</button>}
    </>}/>
    {scan.isError&&<p role="alert">{actionError(scan.error,'Scan could not be queued.')}</p>}
    {scan.data&&<p role="status">Scan request accepted for {scan.data.commitSha.slice(0,9)}.</p>}
    {disconnect.isError&&<p role="alert">Repository could not be disconnected.</p>}
    <section className="panel"><h2>Recent scans</h2>
      {scans.isError?<Missing text="Scan history could not be loaded."/>:scans.isPending?<Load text="Loading scans"/>:
        scans.data.items.length?scans.data.items.map(s=><div className="list-row" key={s.id}><Badge tone={s.status}>{s.status}</Badge><code>{s.commitSha.slice(0,9)}</code><small>{s.progress}% · {new Date(s.createdAtUtc).toLocaleString()}</small></div>):
        <Empty title="No scan history" text="Queue a scan to index supported source files."/>}</section>
    {scans.isSuccess&&<>
      <section className="panel"><h2>API endpoints</h2>
        {endpoints.isPending?<Load text="Loading endpoints"/>:endpoints.isError&&!endpoints.data?<Missing text="Endpoint inventory unavailable."/>:
          endpoints.data?.pages[0].page.items.length?endpoints.data.pages.flatMap(p=>p.page.items).map(e=><div className="list-row" key={e.id}><Badge tone={e.method}>{e.method}</Badge><code>{e.route}</code><small>{e.path}</small></div>):
          <p>No indexed endpoints.</p>}
        {endpoints.isFetchNextPageError&&<p role="alert">Could not load more endpoints.</p>}
        {endpoints.hasNextPage&&<button disabled={endpoints.isFetching} onClick={()=>void endpoints.fetchNextPage()}>Load more endpoints</button>}
      </section>
      <section className="panel"><h2>Source metadata</h2>
        {files.isPending?<Load text="Loading source metadata"/>:files.isError&&!files.data?<Missing text="Source metadata unavailable."/>:
          files.data?.pages[0].page.items.length?files.data.pages.flatMap(p=>p.page.items).map(f=><div className="list-row" key={f.id}><Code2 size={14}/><code>{f.path}</code><small>{f.kind} · {f.byteCount} bytes</small></div>):
          <p>No indexed source files.</p>}
        {files.isFetchNextPageError&&<p role="alert">Could not load more source files.</p>}
        {files.hasNextPage&&<button disabled={files.isFetching} onClick={()=>void files.fetchNextPage()}>Load more files</button>}
      </section>
    </>}
  </div>
}
function Pulls({user}:{user:User}){
  const w=useWorkspace(user)
  const repos=useQuery({queryKey:['repositories',w.id],queryFn:()=>api.repositories(w.id)})
  const [repo,setRepo]=useState('')
  const items=repos.data?.items.filter(r=>r.status==='Connected')??[]
  const selected=items.find(r=>r.id===repo)?.id??items[0]?.id
  return <div className="page">
    <Heading tag="CHANGE REVIEW" title="Pull requests" text="Open pull requests from this repository. Drafts and forks are excluded."/>
    {repos.isPending?<Load text="Loading repositories"/>:repos.isError?<Missing text="Could not load repositories."/>:!selected?
      <Link className="button primary" to="/app/repositories">Connect a repository</Link>:
      <>
        <label className="filter">Repository<select value={selected} onChange={e=>setRepo(e.target.value)}>
          {items.map(r=><option key={r.id} value={r.id}>{r.fullName}</option>)}
        </select></label>
        <PullList key={selected} workspace={w.id} repo={selected} repoName={items.find(r=>r.id===selected)?.fullName} owner={w.role==='Owner'||w.role==='Reviewer'}/>
      </>}
  </div>
}
function PullList({workspace,repo,repoName,owner}:{workspace:string;repo:string;repoName?:string;owner:boolean}){
  const cache=useQueryClient()
  const pulls=useQuery({queryKey:['pulls',workspace,repo],queryFn:()=>api.pulls(workspace,repo),refetchInterval:30000})
  const sync=useMutation({mutationFn:()=>api.syncPulls(workspace,repo),onSuccess:async()=>{
    await Promise.all(['pulls','pull','analyses','summary'].map(key=>cache.invalidateQueries({queryKey:[key,workspace]})))
  }})
  return <section className="panel">
    <div className="panel-title"><h2>Open pull requests</h2>
      {owner&&<button className="button primary" disabled={sync.isPending} onClick={()=>sync.mutate()}>
        <RefreshCw size={15}/>{sync.isPending?'Syncing…':'Sync from GitHub'}
      </button>}
    </div>
    <WebhookHistory workspace={workspace} repo={repo}/>
    {sync.isError&&<p role="alert">Sync failed. Check GitHub App access and Pull requests read permission, then retry.</p>}
    {sync.isSuccess&&!pulls.isError&&<p role="status">Sync complete.</p>}
    {pulls.isPending?<Load text="Loading pull requests"/>:pulls.isError?<Missing text="Could not load pull requests."/>:pulls.data?.length?
      pulls.data.map(p=><PullRow key={p.id} pull={p} workspace={workspace} repoName={repoName}/>):
      <Empty title="No tracked pull requests" text={owner?'Sync from GitHub to import existing open pull requests.':'Ask a workspace owner or repository reviewer to sync open pull requests.'}/>}
  </section>
}
function PullRow({pull,workspace:w,repoName}:{pull:Pull;workspace:string;repoName?:string}){
  const qc=useQueryClient()
  const navigate=useNavigate()
  const [expanded,setExpanded]=useState(false)
  const info=useQuery({
    queryKey:['pull',w,pull.id,pull.headSha],
    queryFn:()=>api.pullDetail(w,pull.id),
    enabled:expanded,
  })
  const m=useMutation({mutationFn:()=>api.analyze(w,pull.id),onSuccess:r=>{
    void qc.invalidateQueries({queryKey:['analyses',w]})
    void qc.invalidateQueries({queryKey:['pull',w,pull.id]})
    if(r)navigate('/app/analyses/'+r.id)
  }})
  return <div className="list-row pull-row">
    <GitPullRequest/>
    <span><b>#{pull.number} {pull.title}</b><small>{pull.targetBranch||'Target unavailable'} · head {pull.headSha.slice(0,9)}</small></span>
    <button className="button outline small" aria-expanded={expanded} onClick={()=>setExpanded(!expanded)}>Details</button>
    {expanded && (info.isPending||info.isFetching?<Load text="Loading pull request"/>:
      info.isError?<Missing text="Pull request details are unavailable."/>:
      info.data.headSha!==pull.headSha||info.data.closedAtUtc?<Missing text="Pull request changed. Refresh the list to see the current revision."/>:
      <>
        <small>Base {info.data.baseSha.slice(0,9)} · {info.data.activeAnalysisId?'Analysis available':'No analysis yet'}</small>
        {info.data.activeAnalysisId&&<Link to={'/app/analyses/'+info.data.activeAnalysisId}>Latest report</Link>}
      </>)}
    {repoName&&<a className="text-link" href={'https://github.com/'+repoName+'/pull/'+pull.number} target="_blank" rel="noreferrer">View on GitHub</a>}
    <button className="button primary small" disabled={m.isPending} onClick={()=>m.mutate()}>{m.isPending?'Queueing':'Analyze'}</button>
    {m.isError&&<p className="field-error" role="alert">{actionError(m.error,'Could not start analysis. Refresh the pull request and retry.')}</p>}
  </div>
}
function AnalysisRows({items,loading,error}:{items:Analysis[];loading:boolean;error:boolean}){if(loading)return <Load text="Loading analyses"/>;if(error)return <Missing/>;return items.length?<div className="table-wrap"><table><thead><tr><th>Repository and pull request</th><th>Commit</th><th>Status</th><th>Risk</th><th>Verification</th><th>Created</th></tr></thead><tbody>{items.map(a=><tr key={a.id}><td><Link className="analysis-link" to={'/app/analyses/'+a.id}><b>{a.repositoryFullName??'Repository'}</b>{a.pullRequestNumber?<small>#{a.pullRequestNumber} {a.pullRequestTitle}</small>:null}</Link></td><td><Link to={'/app/analyses/'+a.id}><code>{a.headSha.slice(0,10)}</code></Link></td><td><Badge tone={a.status}>{a.status}</Badge>{a.supersededAtUtc&&<small> Superseded</small>}</td><td><Badge tone={a.riskLevel||(isRunning(a.status)?'Pending':'Unavailable')}>{a.riskLevel||(isRunning(a.status)?'Pending':'Unavailable')}</Badge></td><td>{a.summary?.intentStatus ?? 'Incomplete'}</td><td>{new Date(a.createdAtUtc).toLocaleDateString()}</td></tr>)}</tbody></table></div>:<Empty title="No analyses yet" text="Reports will appear after a pull request is processed."/>}
function Analyses({user}:{user:User}){
  const w=useWorkspace(user)
  const [includeSuperseded,setIncludeSuperseded]=useState(false)
  const q=useInfiniteQuery({
    queryKey:['analyses',w.id,'history',includeSuperseded], initialPageParam:null as string|null,
    queryFn:({pageParam})=>api.analyses(w.id,50,pageParam,includeSuperseded), getNextPageParam:page=>page.nextCursor,
    refetchInterval:query=>query.state.data?.pages[0].items.some(a=>isRunning(a.status))?10000:false,
  })
  return <div className="page"><Heading tag="REPORTS" title="Analysis history" text="Revision-pinned reports from IntentLock and CodeRipple."/>
    <section className="panel">
      <label><input type="checkbox" checked={includeSuperseded} onChange={e=>setIncludeSuperseded(e.target.checked)}/> Include superseded runs</label>
      <AnalysisRows items={q.data?.pages.flatMap(p=>p.items)??[]} loading={q.isPending} error={q.isError&&!q.data}/>
      {q.isFetchNextPageError&&<p role="alert">Could not load older analyses.</p>}
      {q.hasNextPage&&<button className="button outline" disabled={q.isFetching} onClick={()=>void q.fetchNextPage()}>Load older analyses</button>}
    </section></div>
}
function Report({user}:{user:User}) {
  const w=useWorkspace(user)
  const {id=''}=useParams()
  const navigate=useNavigate()
  const cache=useQueryClient()
  const q=useQuery({
    queryKey:['analysis',w.id,id],queryFn:()=>api.analysis(w.id,id),
    refetchInterval: query => {
      const run = query.state.data
      if (!run || run.supersededAtUtc) return false
      if (isRunning(run.status) || run.checkState === 'Pending') return 4000
      return run.checkState === 'Retry' || run.checkState === 'InProgress' ? 15000 : false
    },
  })
  const refreshLists=()=> {
    for(const key of ['pull','analyses','summary','trends']) void cache.invalidateQueries({queryKey:[key,w.id]})
  }
  const retry=useMutation({mutationFn:()=>api.retry(w.id,id),onSuccess:run=>{
    void cache.invalidateQueries({queryKey:['analysis',w.id,id]})
    refreshLists()
    navigate('/app/analyses/'+run.id)
  }})
  const cancel=useMutation({mutationFn:()=>api.cancel(w.id,id),onSuccess:run=>{
    cache.setQueryData(['analysis',w.id,id],run)
    refreshLists()
  }})
  if(q.isPending)return <Load text="Loading analysis report"/>
  const a=q.data
  if(!a || q.isError)return <Missing text="Could not load this analysis. Check your workspace and try again."/>
  const risk=a.summary?.risk
  const running=isRunning(a.status)
  const error=retry.error??cancel.error
  const completed=a.status==='Completed'
  const gitHubUrl=a.repositoryFullName&&a.pullRequestNumber?'https://github.com/'+a.repositoryFullName+'/pull/'+a.pullRequestNumber:null
  return <div className="page">
    <Link className="text-link back-link" to="/app/analyses"><ChevronLeft size={14}/> Analysis history</Link>
    <Heading tag="ANALYSIS REPORT"
      title={a.pullRequestNumber?'PR #'+a.pullRequestNumber+(a.pullRequestTitle?' · '+a.pullRequestTitle:''):'Pull request analysis'}
      text={(a.repositoryFullName?a.repositoryFullName+' · ':'')+'Base '+a.baseSha.slice(0,10)+' → head '+a.headSha.slice(0,10)}
      action={<>
        {!a.supersededAtUtc && (running?
          <button className="button outline small" disabled={cancel.isPending} onClick={()=>{if(window.confirm('Cancel this running analysis?'))cancel.mutate()}}>Cancel</button>:
          <button className="button outline small" disabled={retry.isPending} onClick={()=>{if(!completed||window.confirm('Run this analysis again for the same revision?'))retry.mutate()}}><RefreshCw size={14}/> {completed?'Re-run analysis':'Retry'}</button>)}
        {gitHubUrl&&<a className="button outline small" href={gitHubUrl} target="_blank" rel="noreferrer"><GitPullRequest size={14}/> View on GitHub</a>}
        {a.summary&&<Link className="button outline small" to={'/app/graph/'+id}><Network size={14}/> Graph</Link>}
      </>}/>
    {error&&<p className="field-error" role="alert">{actionError(error,'This run could not be updated. Refresh and try again.')}</p>}
    {a.supersededAtUtc&&<p role="status">Superseded by a newer revision or policy. This report is historical.</p>}
    <section className="report-banner">
      <Badge tone={a.status}>{a.status}</Badge>
      {risk&&<><Badge tone={risk.level}>{risk.level} risk</Badge>
        <b>{a.summary?.intentStatus==='Blocked'?'Confirmed policy violations':risk.requiredVerificationPassed?'Configured policy checks passed':risk.requiredVerificationComplete?'Review required':'Verification incomplete'}</b>
        <span>{risk.confirmed} confirmed · {risk.potential} potential · {risk.incomplete} incomplete</span></>}
      <span>GitHub check {a.checkConclusion || a.checkState || 'not published'}{a.policyVersion!=null?' · policy v'+a.policyVersion:''}{a.intentVersionId?' · approved intent pinned':''}</span>
    </section>
    {risk?.reasons?.length?<section className="panel"><h2>Why this risk level</h2>{risk.reasons.map((reason,index)=><div className="list-row" key={reason.category+index}>
      <Badge tone={reason.level}>{reason.level}</Badge><b>{humanize(reason.category)}{reason.count>1?' · '+reason.count:''}</b><small>{reason.explanation}</small>
    </div>)}</section>:null}
    {running?<Load text={'Analysis '+a.status.toLowerCase()+' · '+a.progress+'%'}/>:
      <>
        {!a.summary&&<p role="status">Verification incomplete. This run produced no risk assessment.</p>}
        <ReportEvidence key={id} a={a} workspace={w.id}/>
      </>}
  </div>
}

const findingGroups=[['ConfirmedViolation','Confirmed violations'],['PotentialImpact','Potential impacts'],['IncompleteVerification','Incomplete verification'],['Informational','Informational']] as const
const severityRank:Record<string,number>={Critical:0,High:1,Medium:2,Low:3,Info:4}
// Confirmed violations, potential impacts and incomplete verification are reported separately, most severe first.
function groupFindings(items:Finding[]){
  const known=new Set<string>(findingGroups.map(([key])=>key))
  const sorted=[...items].sort((x,y)=>(severityRank[x.severity]??5)-(severityRank[y.severity]??5))
  return [...findingGroups.map(([key,title])=>({key:key as string,title:title as string,items:sorted.filter(f=>f.category===key)})),
    {key:'other',title:'Other findings',items:sorted.filter(f=>!known.has(f.category))}].filter(group=>group.items.length)
}
function FindingCard({f}:{f:Finding}){
  return <article className="finding">
    <div className="finding-meta"><Badge tone={f.category}>{humanize(f.category)}</Badge><Badge tone={f.severity}>{f.severity}</Badge>{f.overrideId&&<Badge>Overridden</Badge>}<small>{f.engine} · confidence {f.confidence.toLowerCase()}{f.detectionStatus?' · '+humanize(f.detectionStatus).toLowerCase():''}</small></div>
    <h3>{f.summary}</h3>{f.path&&<code>{f.path}{f.line?':'+f.line:''}</code>}{f.evidence&&<pre>{f.evidence}</pre>}<p>{f.remediation||'Review the source evidence and policy.'}</p>
  </article>
}
function ImpactSummary({impact,names}:{impact:Impact;names:Map<string,string>}){
  const projects=impact.affectedProjects??[]
  const repos=impact.affectedRepositories??[]
  const paths=impact.paths??[]
  if(!projects.length&&!repos.length&&!paths.length)return <p className="impact-summary">No downstream impact paths were returned. Check the coverage gaps before relying on this.</p>
  return <div className="impact-summary"><h3>Affected modules</h3>
    <p>{paths.length} impact path{paths.length===1?'':'s'} · {projects.length} project{projects.length===1?'':'s'} · {repos.length} repositor{repos.length===1?'y':'ies'}{impact.truncated?' · limited to the configured bound':''}</p>
    {projects.length?<div className="chip-row">{projects.map(project=><code key={project}>{project}</code>)}</div>:null}
    {repos.length?<div className="chip-row">{repos.map(repo=><code key={repo}>{names.get(repo)??'Repository outside this workspace'}</code>)}</div>:null}
  </div>
}
function ReportEvidence({a,workspace}:{a:Analysis;workspace:string}){
  const id=a.id
  const fs=useInfiniteQuery({
    queryKey:['findings',workspace,id],initialPageParam:null as string|null,
    queryFn:({pageParam})=>api.findings(workspace,id,pageParam),getNextPageParam:page=>page.nextCursor,
  })
  const findings=fs.data?.pages.flatMap(page=>page.items)??[]
  const impact=useQuery({queryKey:['impact',workspace,id],queryFn:()=>api.impact(workspace,id)})
  const tests=useQuery({queryKey:['regression',workspace,id],queryFn:()=>api.regression(workspace,id)})
  const changes=useQuery({queryKey:['api-changes',workspace,id],queryFn:()=>api.apiChanges(workspace,id)})
  const schemas=useQuery({queryKey:['schema-changes',workspace,id],queryFn:()=>api.schemaChanges(workspace,id)})
  const repositories=useQuery({queryKey:['repositories',workspace],queryFn:()=>api.repositories(workspace)})
  const names=new Map((repositories.data?.items??[]).map(item=>[item.id,item.fullName]))
  return <>
    <section className="panel"><h2>Changed files and symbols</h2>
    {impact.isPending?<Load text="Loading changes"/>:impact.isError?<section role="alert"><Missing text="Source change details are unavailable for this analysis."/><button className="button outline" onClick={()=>void impact.refetch()}>Retry loading</button></section>:impact.data?.changes.length?impact.data.changes.map((change)=><div className="list-row" key={change.path+change.kind+change.symbol}><Badge tone={change.kind}>{change.kind}</Badge><code>{change.path}{change.line?":"+change.line:""}</code>{change.symbol&&<small>{change.symbol}</small>}<small>{change.explanation}</small></div>):<Missing text="CodeRipple did not return supported source changes."/>}{impact.data&&<ImpactSummary impact={impact.data} names={names}/>}</section><div className="two-panels"><section className="panel">
    <h2>Findings</h2>{fs.isPending?<Load text="Loading findings"/>:fs.isError&&!fs.data?<section role="alert"><Missing text="Findings could not be loaded."/><button className="button outline" onClick={()=>void fs.refetch()}>Retry loading</button></section>:findings.length?groupFindings(findings).map(group=><div className="finding-group" key={group.key}><h3 className="group-title">{group.title}<span>{group.items.length}</span></h3>{group.items.map(f=><FindingCard key={f.id} f={f}/>)}</div>):<Empty title="No findings returned" text="Review coverage before relying on this result."/>}
    {fs.isFetchNextPageError&&<p role="alert">Additional findings could not be loaded.</p>}
    {fs.hasNextPage&&<button className="button outline" disabled={fs.isFetching} onClick={()=>void fs.fetchNextPage()}>Load more findings</button>}</section>
    <section className="panel">
    <h2>Regression tests</h2>{a.summary?.regressionStatus && <p>Trusted tests · {a.summary.regressionStatus}</p>}{tests.isPending?<Load text="Loading regression results"/>:tests.isError?<section role="alert"><Missing text="Regression results could not be loaded."/><button className="button outline" onClick={()=>void tests.refetch()}>Retry loading</button></section>:tests.data?.required.length?tests.data.required.map((t,i)=><div className="list-row" key={i}><Badge tone={t.status}>{t.status}</Badge><b>{t.job}</b><small>{t.reason}</small></div>):<Missing text="Not configured or not verified. No trusted job results are available."/>}
    {tests.data?.verified.map(t=><div key={t.runId+'-'+t.jobId} className="list-row"><Badge tone={t.conclusion??'Unknown'}>{t.conclusion??'Unknown'}</Badge>{t.job}{t.artifact&&<small>{t.artifact.passed} passed · {t.artifact.failed} failed · {t.artifact.skipped} skipped</small>}</div>)}
    <h2>API changes</h2>{changes.isPending?<Load text="Loading API changes"/>:changes.isError?<section role="alert"><Missing text="API changes could not be loaded."/><button className="button outline" onClick={()=>void changes.refetch()}>Retry loading</button></section>:changes.data?.changes?.length?changes.data.changes.map((c,i)=><div className="list-row" key={c.path+c.kind+i}><Badge tone={c.compatibility}>{c.compatibility}</Badge><code>{c.method} {c.route}</code><small>{c.explanation}</small></div>):<Missing text="No API contract changes returned."/>}
    <h2>Schema changes</h2>{schemas.isPending?<Load text="Loading schema changes"/>:schemas.isError?<section role="alert"><Missing text="Schema changes could not be loaded."/><button className="button outline" onClick={()=>void schemas.refetch()}>Retry loading</button></section>:schemas.data?.changes?.length?schemas.data.changes.map((c,i)=><div className="list-row" key={c.path+c.operation+i}><Badge tone={c.operation}>{c.operation}</Badge><code>{c.table}.{c.column}</code><small>{c.explanation}</small></div>):<Missing text="No supported schema changes returned."/>}</section></div><section className="panel">
    <CoverageDetails analysis={a}/></section>
  </>
}
function Onboarding({user}:{user:User}){const w=useWorkspace(user);const install=useMutation({mutationFn:()=>api.installUrl(w.id),onSuccess:r=>location.assign(r.url)});return <div className="page"><Heading tag="GETTING STARTED" title="Connect your first repository" text="Install the GitHub App, connect a repository and queue an initial scan."/><section className="panel onboarding"><p><Check/> Signed in as {user.login}</p><p>Install DevShield for selected repositories.</p>{w.role==='Owner'&&<button className="button primary" disabled={install.isPending} onClick={()=>install.mutate()}>Install GitHub App <ArrowRight size={15}/></button>}<Link to="/app/repositories">Choose repository</Link>{install.isError&&<Missing text="GitHub App setup is unavailable."/>}</section><section className="panel"><h2>Setup steps</h2><ol className="setup-steps">{[
  ['Install or link the GitHub App','Give DevShield access to the repositories you choose, or link an installation you already have.','/app/repositories','Open repositories'],
  ['Connect a repository','Pick an authorized repository and connect it to this workspace. Open pull requests are imported automatically.','/app/repositories','Choose repository'],
  ['Run the first scan','Open the repository and select Scan to index its source files and API endpoints.','/app/repositories','Open repositories'],
  ['Register an intent','Describe what a pull request is allowed to change and what must stay protected.','/app/intents/new','Register intent'],
  ['Analyze a pull request','Open Pull requests, sync from GitHub if needed, and select Analyze.','/app/pull-requests','Open pull requests'],
].map(([title,text,to,label],index)=><li key={title}><i>{index+1}</i><span><b>{title}</b><small>{text}</small></span><Link className="text-link" to={to}>{label} <ArrowRight size={14}/></Link></li>)}</ol></section></div>}
function Content(){const q=useQuery({queryKey:['me'],queryFn:api.me,retry:false});if(q.isPending)return <Load text="Loading workspace"/>;if(q.isError||!q.data)return <main className="auth-page" role="alert"><Shield/><h1>Workspace session unavailable</h1><p>DevShield could not verify your session. Try again or sign in with GitHub.</p><button className="button primary" onClick={()=>void q.refetch()} disabled={q.isFetching}>{q.isFetching?'Checking session…':'Try again'}</button><a className="button outline" href="/api/v1/auth/github">Sign in with GitHub <ArrowRight size={15}/></a><Link to="/">Return to home</Link></main>;const u=q.data;if(!u.workspaces.length)return <main className="auth-page"><h1>No workspace access</h1><p>Ask a workspace owner to add your account.</p><Link to="/">Return home</Link></main>;return <WorkspaceRoutes user={u}/>}
function WorkspaceRoutes({user:u}:{user:User}) {
  const w=useWorkspace(u)
  const location=useLocation()
  const navigate=useNavigate()
  const requested=new URLSearchParams(location.search).get('workspaceId')
  const allowed=u.workspaces.some(item=>item.id===requested)
  useEffect(()=>{
    if(!requested || !allowed) return
    useUi.getState().selectWorkspace(requested)
    const params=new URLSearchParams(location.search)
    params.delete('workspaceId')
    navigate({pathname:location.pathname,search:params.toString()},{replace:true})
  },[requested,allowed,location.pathname,location.search,navigate])
  if(requested && !allowed) return <main className="auth-page"><h1>Workspace unavailable</h1><Link to="/app">Return to your workspace</Link></main>
  if(requested) return <Load text="Loading workspace"/>
  return <Shell key={w.id} user={u}><Routes><Route index element={<Dashboard user={u}/>}/><Route path="repositories" element={<Repositories user={u}/>}/><Route path="repositories/:id" element={<RepositoryDetail user={u}/>}/><Route path="pull-requests" element={<Pulls user={u}/>}/><Route path="analyses" element={<Analyses user={u}/>}/><Route path="analyses/:id" element={<Report user={u}/>}/><Route path="graph/:id" element={<DependencyGraph user={u}/>}/><Route path="intents" element={<Intents user={u}/>}/><Route path="intents/new" element={<IntentForm user={u}/>}/><Route path="intents/:id/edit" element={<IntentForm user={u}/>}/><Route path="rules" element={<Rules user={u}/>}/><Route path="onboarding" element={<Onboarding user={u}/>}/><Route path="*" element={<section className="page"><h1>Page not found</h1><Link to="/app">Return to overview</Link></section>}/></Routes></Shell>}
function Docs(){return <main className="auth-page"><Shield/><h1>DevShield documentation</h1><p>Architecture, supported patterns, security, and local setup.</p><a className="button primary" href="https://github.com/Ektha2003/DevShield/tree/main/docs">Browse docs <ArrowRight size={15}/></a><Link to="/">Back</Link></main>}
const authorizationHelp = new Map([
  ['app-client', 'Ask the DevShield administrator to check GitHub:AppClientId and GitHub:AppClientSecret against the same GitHub App, then restart the API. Return to Repositories and select “Link an existing installation” again.'],
  ['login-client', 'GitHub rejected the sign-in credentials. Ask the administrator to verify the OAuth client ID and secret on the server.'],
  ['request', 'The authorization request was incomplete, expired or already used. Start again in the same browser and keep one authorization tab open.'],
  ['callback', 'Ask the administrator to check that the GitHub callback URL matches the DevShield HTTPS address and callback path.'],
  ['email', 'Verify your primary email address on GitHub, then start authorization again.'],
  ['claim-session', 'Sign in again with a workspace owner account, then restart linking from Repositories.'],
  ['claim-account', 'Use the same GitHub account you used to sign in to DevShield. Restart linking from Repositories.'],
  ['provider', 'DevShield could not complete the request with GitHub. Retry in a few minutes. If the problem persists, ask the administrator to check GitHub access.'],
  ['exchange', 'GitHub did not issue an access token. Start authorization again.'],
])

function AuthorizationError() {
  const reason = new URLSearchParams(useLocation().search).get('reason') ?? ''
  const appClient = reason === 'app-client'
  return <main className="auth-page" role="alert">
    <Shield/>
    <h1>{appClient ? 'GitHub rejected the GitHub App credentials' : 'GitHub authorization could not be completed'}</h1>
    <p className="max-w-xl leading-relaxed">{authorizationHelp.get(reason) ?? 'Start a new authorization request. For installation access, use an account that administers the installation.'}</p>
    <Link className="button primary" to="/app/repositories">Return to repositories</Link>
    {!appClient && <a href="/api/v1/auth/github">Sign in again</a>}
  </main>
}

function RoutesRoot(){return <Routes><Route path="/" element={<Landing/>}/><Route path="/docs" element={<Docs/>}/><Route path="/auth/error" element={<AuthorizationError/>}/><Route path="/app/*" element={<Content/>}/><Route path="*" element={<Navigate to="/" replace/>}/></Routes>}
export default function App(){const [client]=useState(createQueryClient);return <QueryClientProvider client={client}><BrowserRouter><RoutesRoot/></BrowserRouter></QueryClientProvider>}
