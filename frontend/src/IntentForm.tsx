import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { ArrowLeft, ArrowRight, Check, GitBranch, ShieldCheck } from 'lucide-react'
import { actionError, api, type Intent, type Repository, type User } from './api'
import { intentFormSchema, lines, type IntentFormValues } from './intent-form-schema'
import { globMatcher, toggle } from './intent-paths'
import { PathPicker, Contracts, TrustedTests } from './IntentSelectors'
import { useUi } from './store'
import './intent-wizard.css'

const steps = ['Development requirement', 'Allowed change scope', 'Protection and verification', 'Review and save']
const fields: (keyof IntentFormValues)[][] = [
  ['repositoryId','title','description','expectedBehaviour','preserveBehaviour','targetBranch','pullRequestId','issueNumber'],
  ['allowedPaths'], ['protectedPaths','protectedContracts','requiredTests'],
]

export default function IntentForm({user}:{user:User}) {
  const selected = useUi(s=>s.workspaceId)
  const active = user.workspaces.find(w=>w.id===selected) ?? user.workspaces[0]
  const {id} = useParams()
  const [params] = useSearchParams()
  const repos = useQuery({queryKey:['repositories',active.id],queryFn:()=>api.repositories(active.id)})
  const current = useQuery({queryKey:['intent',active.id,id],queryFn:()=>api.intent(active.id,id!),enabled:!!id})
  const initial = current.data?.repositoryId ?? params.get('repositoryId')
  return <div className="page intent-wizard">
    <header className="page-heading"><div><small>INTENTLOCK</small><h1>{id?'Edit intent':'Register intent'}</h1>
      <p>Define the change, review its boundaries and choose what to verify.</p></div>
      <Link className="button outline" to="/app/intents">Back to intents</Link></header>
    {repos.isPending || (id && current.isPending) ? <p role="status">Loading repositories and intent…</p> :
      repos.isError || current.isError ? <p role="alert">Unable to load the repository or intent. Check your workspace access.</p> :
      !repos.data.items.length ? <Link className="button primary" to="/app/repositories">Connect a repository</Link> :
      <Wizard key={active.id+(id??'')} active={active} editing={current.data} repositories={repos.data.items} initial={initial}/>}
  </div>
}

function Wizard({active,editing,repositories,initial}:{active:User['workspaces'][number]; editing?:Intent; repositories:Repository[];initial:string|null}) {
  const navigate = useNavigate()
  const cache = useQueryClient()
  const editId = editing?.id
  const existing = editing?.definition
  const first = repositories.find(r=>r.id===initial)
  const [step,setStep] = useState(0)
  useEffect(()=>{
    if (step>0) document.getElementById('intent-step')?.focus()
  },[step])
  const [number,setNumber] = useState(0)
  const form = useForm<IntentFormValues>({
    resolver:zodResolver(intentFormSchema),
    defaultValues:{
      repositoryId:first?.id??'', pullRequestId:editing?.pullRequestId??'', issueNumber:editing?.issueNumber?.toString()??'',
      title:editing?.title??'', description:editing?.description??'', expectedBehaviour:existing?.expectedBehaviour??'',
      preserveBehaviour:existing?.preserveBehaviour??'', targetBranch:editing?.targetBranch??first?.defaultBranch??'',
      allowedPaths:existing?.allowedPaths.join('\n')??'', protectedPaths:existing?.protectedPaths?.join('\n')??'',
      protectedContracts:existing?.protectedContracts?.map(r=>r.method+' '+r.selector+' | '+r.path).join('\n')??'',
      requiredTests:existing?.requiredTests?.map(t=>[t.workflowId,t.workflowPath,t.recipeSha256,t.job,t.artifactName??''].join('|')).join('\n')??'',
    },
  })
  const { register, control, setValue, handleSubmit, formState:{errors} } = form
  const v = useWatch({control})
  const repositoryId = v.repositoryId??''
  const repo = repositories.find(r=>r.id===repositoryId)
  const w = active.id
  const options = useQuery({queryKey:['intent-options',w,repositoryId],enabled:!!repo,queryFn:()=>api.intentOptions(w,repositoryId),retry:false,refetchOnWindowFocus:false})
  const meta = options.data
  const defaultBranch = meta?.defaultBranch ?? repo?.defaultBranch ?? ''
  const branch = v.targetBranch??''
  useEffect(()=>{
    if (!editing && meta?.defaultBranch && !number && !form.getFieldState('targetBranch').isDirty)
      form.setValue('targetBranch',meta.defaultBranch)
  }, [editing,meta,number,form])
  const linked = useQuery({queryKey:['intent-linked',w,editing?.pullRequestId],enabled:!!editing?.pullRequestId,
    queryFn:()=>api.pullDetail(w,editing!.pullRequestId!)})
  const pr = number || (v.pullRequestId ? linked.data?.number : undefined)
  const pull = meta?.pulls?.find(p=>p.number===pr)
  const tree = useQuery({queryKey:['intent-tree',w,repositoryId,branch],enabled:!!repo && !!branch && !options.isLoading,
    queryFn:()=>api.intentTree(w,repositoryId,branch),retry:false,refetchOnWindowFocus:false})
  const changes = useQuery({queryKey:['intent-changes',w,repositoryId,pr,pull?.headSha],enabled:!!repo && !!pr && !!pull?.eligible,
    queryFn:()=>api.intentChanges(w,repositoryId,pr!),retry:false,refetchOnWindowFocus:false})
  const files = tree.data?.files??[]
  const overlaps = useMemo(()=>{
    const allowed = lines(v.allowedPaths??'').slice(0,100).map(globMatcher)
    const protectedGlobs = lines(v.protectedPaths??'').slice(0,100).map(globMatcher)
    if (!protectedGlobs.length) return []
    return [...new Set([...(tree.data?.files??[]),...(changes.data?.paths??[])])].filter(p=>allowed.some(m=>m(p)) && protectedGlobs.some(m=>m(p)))
  },[v.allowedPaths,v.protectedPaths,tree.data,changes.data])
  const picker = (field:'allowedPaths'|'protectedPaths'|'protectedContracts'|'requiredTests')=>({
    value:v[field]??'',onChange:(text:string)=>{setValue(field,text,{shouldDirty:true});form.clearErrors(field)},
  })
  const changeBase = (next:string)=>{
    if (next!==branch) {
      setValue('targetBranch',next,{shouldDirty:true})
      setValue('requiredTests','')
      setValue('protectedContracts','')
    }
  }
  const save = useMutation({
    mutationFn: (values: IntentFormValues) => {
      const body = { title: values.title.trim(), description: values.description.trim(), targetBranch: values.targetBranch.trim(), pullRequestNumber: number || undefined, pullRequestId: number ? null : values.pullRequestId || null, issueNumber: values.issueNumber ? Number(values.issueNumber) : null, definition: {
        expectedBehaviour: values.expectedBehaviour, preserveBehaviour: values.preserveBehaviour,
        allowedPaths: lines(values.allowedPaths), protectedPaths: lines(values.protectedPaths),
        protectedContracts: lines(values.protectedContracts).map((entry) => {
          const [operation, path = ''] = entry.split('|').map((part) => part.trim())
          const [method, ...route] = operation.split(/\s+/)
          const original = existing?.protectedContracts?.find(r=>r.path===path && r.method===method.toUpperCase() && r.selector===route.join(' '))
          return original ?? { type: 'ProtectedApiContract', path, method: method.toUpperCase(), selector: route.join(' ') }
        }),
        requiredTests: lines(values.requiredTests).map((entry) => {
          const [workflowId, workflowPath, recipeSha256, ...job] = entry.split('|').map((part) => part.trim())
          return { workflowId: Number(workflowId), workflowPath, recipeSha256, job: job[0] ?? '', artifactName: job[1] || null }
        }),
        behaviourAssertions: editing?.definition?.behaviourAssertions ?? [],
        severity: editing?.definition?.severity,
      } }
      return editId ? api.updateIntent(active.id, editId, body) : api.createIntent(active.id, values.repositoryId, body)
    },
    onSuccess: async (_result, values) => { await cache.invalidateQueries({ queryKey: ['intents', active.id, values.repositoryId] }); await cache.invalidateQueries({ queryKey: ['pulls', active.id] }); await cache.invalidateQueries({ queryKey: ['intent', active.id, editId] }); navigate('/app/intents?repositoryId=' + values.repositoryId) },
  })

  const next = async()=>{
    if (!await form.trigger(fields[step],{shouldFocus:true})) return
    if (step===0 && !repo) return
    setStep(step+1)
  }
  const selectedPaths = lines(v.allowedPaths??'')
  const selection = <div className="iw-repo"><GitBranch size={16}/>{repo?.fullName} · {branch} {pr?' · #'+pr:''}
    {tree.data?.commitSha && <code>{tree.data.commitSha.slice(0,10)}</code>}</div>
  const status = <>{tree.isLoading && <p role="status">Reading the GitHub tree and OpenAPI documents…</p>}
    {tree.isError && <p role="alert">File preview unavailable. Check the branch and Contents permission. <button type="button" onClick={()=>void tree.refetch()}>Retry</button></p>}
    {tree.data?.limitations?.map(note=><p key={note}>{note}</p>)}</>
  return <form className="iw" noValidate onSubmit={e=>{
    if (step!==3) { e.preventDefault(); void next() }
    else void handleSubmit(values=>save.mutate(values), failures=>setStep(Math.max(0,fields.findIndex(group=>group.some(f=>failures[f])))))(e)
  }}>
    <ol className="iw-steps">{steps.map((s,i)=><li key={s} aria-current={i===step?'step':undefined} className={i<step?'done':''}>
      <span>{i<step?<Check size={16}/>:i+1}</span>{s}</li>)}</ol>
    <div className="panel iw-body">
      <div className="iw-heading"><h2 tabIndex={-1} id="intent-step">{steps[step]}</h2>{step>0 && selection}</div>
      {editing?.status==='Active' && <p className="iw-note">Saving creates a draft. Version {editing.version} remains active until a reviewer approves a replacement.</p>}
      {step===0 && <>
        <div className="iw-grid">
          <label>Repository<select {...register('repositoryId',{onChange:e=>{
            setNumber(0); setValue('pullRequestId',''); setValue('issueNumber','')
            setValue('targetBranch',repositories.find(r=>r.id===e.target.value)?.defaultBranch??'',{shouldDirty:false})
            for(const key of ['allowedPaths','protectedPaths','protectedContracts','requiredTests'] as const)setValue(key,'')
          }})} disabled={!!editId}><option value="">Select repository</option>{repositories.map(r=><option key={r.id} value={r.id}>{r.fullName}</option>)}</select></label>
          <label>Pull request<select aria-label="Pull request" value={pr??''} disabled={!repo||options.isLoading} onChange={e=>{
            const chosen=meta?.pulls?.find(p=>p.number===Number(e.target.value))
            setNumber(chosen?.number??0)
            setValue('pullRequestId',chosen ? '' : editing?.pullRequestId??'')
            changeBase(chosen?.targetBranch??(editing?.pullRequestId?editing.targetBranch:defaultBranch))
          }}>
            <option value="">{editing?.pullRequestId?'Keep current link':'Draft without a pull request'}</option>
            {pr && !pull && <option value={pr}>Previously linked #{pr}</option>}
            {meta?.pulls?.map(p=><option key={p.number} value={p.number} disabled={!p.eligible}>#{p.number} · {p.title} · @{p.author??'unknown'} · {p.sourceBranch} → {p.targetBranch} · {p.status}{!p.eligible?' (ineligible)':''}</option>)}
          </select></label>
          <label>Target branch<select aria-label="Target branch" value={branch} disabled={!repo||!!pr} onChange={e=>changeBase(e.target.value)}>
            {!branch && <option value="">Select branch</option>}
            {[...new Set([defaultBranch,branch,...(meta?.branches??[])])].filter(Boolean).map(b=><option key={b} value={b}>{b}{b===defaultBranch?' (default)':''}</option>)}</select></label>
          <label>GitHub issue number (optional)<input inputMode="numeric" {...register('issueNumber')}/></label>
        </div>
        {(v.requiredTests || v.protectedContracts) && <p>Changing the target branch clears API and workflow selections so you can review the new baseline.</p>}
        {options.isLoading && <p role="status">Loading GitHub branches, PRs and workflows…</p>}
        {options.isError && <p role="alert">GitHub metadata unavailable. You can save an unlinked draft. <button type="button" onClick={()=>void options.refetch()}>Retry</button></p>}
        {meta?.limitations?.map(note=><p key={note}>{note}</p>)}
        {meta?.pulls?.length===0 && <p>No open pull requests. Save a draft and link one later.</p>}
        {linked.isError && v.pullRequestId && <p role="alert">The existing PR could not be loaded. Its link will be retained unless you select another PR.</p>}
        {pull && <p>#{pull.number} · {pull.title} · @{pull.author} · {pull.sourceBranch} → {pull.targetBranch} · {pull.status}</p>}
        <label>Title<input {...register('title')} maxLength={160} placeholder="What are you changing?"/></label>
        <label>Description<textarea {...register('description')} placeholder="Describe the development requirement and its purpose."/></label>
        <div className="iw-grid"><label>Expected behaviour<textarea {...register('expectedBehaviour')}/></label>
          <label>What must remain unchanged?<textarea {...register('preserveBehaviour')}/></label></div>
        <p className="iw-note">Descriptions guide reviewers. Only selected rules, supported assertions and trusted tests are checked automatically.</p>
      </>}
      {step===1 && <>
        {status}
        {pr && <section className="iw-group"><h3>Suggested from PR #{pr}</h3><p>Select each path you intend to allow. Renames include the old and new paths.</p>
          {meta && !pull?.eligible && <p>No current comparison is available for this link. Choose an eligible open PR to see suggestions.</p>}
          {changes.isLoading && <p role="status">Comparing commits…</p>}
          {changes.isError && <p role="alert">Could not retrieve the current comparison. <button type="button" onClick={()=>void changes.refetch()}>Retry</button></p>}
          {changes.data && changes.data.headSha !== pull?.headSha && <p role="alert">The PR changed. <button type="button" onClick={()=>void options.refetch()}>Refresh PR metadata</button></p>}
          {changes.data?.limitation && <p>{changes.data.limitation}</p>}
          <div className="iw-tree">{changes.data?.headSha===pull?.headSha && changes.data?.paths.map(path=><label key={path}><input type="checkbox" aria-label={'Allow '+path}
            disabled={/[*?]/.test(path)||path.trim()!==path} checked={selectedPaths.includes(path)}
            onChange={()=>picker('allowedPaths').onChange(toggle(selectedPaths,path).join('\n'))}/><code>{path}</code></label>)}</div>
        </section>}
        <PathPicker key="allowed" label="Allowed paths" files={files} {...picker('allowedPaths')}/>
      </>}
      {step===2 && <>
        {status}
        <p>Protected files take precedence over allowed paths. Selecting a folder protects everything beneath it.</p>
        <PathPicker key="protected" label="Protected paths" files={files} {...picker('protectedPaths')}/>
        <Contracts contracts={tree.data?.contracts??[]} {...picker('protectedContracts')}/>
        <TrustedTests fullName={repo?.fullName??''} workspace={w} repo={repositoryId} branch={branch} workflows={meta?.workflows??[]} {...picker('requiredTests')}/>
      </>}
      {step===3 && <>
        <section className="iw-group"><h3>{v.title}</h3><p>{v.description}</p>
          <p>{pr?'Link to #'+pr:v.pullRequestId?'Keep existing link':'Unlinked draft'}{v.issueNumber?' · Issue #'+v.issueNumber:''}</p>
          {v.expectedBehaviour && <p>Expected · {v.expectedBehaviour}</p>}{v.preserveBehaviour && <p>Preserve · {v.preserveBehaviour}</p>}
        </section>
        {([['Allowed paths',v.allowedPaths],['Protected paths',v.protectedPaths],['API operations',v.protectedContracts],['Trusted tests',v.requiredTests]] as const).map(([name,value])=>
          <section key={name} className="iw-review"><h3>{name}</h3>{lines(value??'').length ? lines(value??'').map((line,i)=><code key={i}>{line}</code>):<p>Not configured</p>}</section>)}
        {!!existing?.behaviourAssertions?.length && <p>{existing.behaviourAssertions.length} existing executable assertions will be retained.</p>}
        <p className="iw-note"><ShieldCheck size={18}/> Saving a draft does not approve these changes. Activation requires an eligible open PR and reviewer or owner approval.</p>
      </>}
      {step>=2 && overlaps.length>0 && <details className="iw-note"><summary>{overlaps.length} overlapping paths · protection wins</summary>{overlaps.map(path=><code key={path}>{path}</code>)}</details>}
      {Object.entries(errors).map(([key,error])=><p role="alert" key={key}>{error.message}</p>)}
      {save.isError && <p role="alert">{actionError(save.error,'Could not save. Verify access and sync the latest PR.')}</p>}
      <footer>{step>0 && <button className="button outline" type="button" disabled={save.isPending} onClick={()=>{save.reset();setStep(step-1)}}><ArrowLeft size={15}/> Back</button>}
        <button key={step} className="button primary" type="submit" disabled={save.isPending}>{step<3?'Continue':save.isPending?'Saving…':editId?'Save new version':'Save draft'} <ArrowRight size={15}/></button>
      </footer>
    </div>
  </form>
}
