import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronDown, ChevronRight, FileCode2, Folder, X } from 'lucide-react'
import { api, type IntentOptions, type IntentTree } from './api'
import { lines, validGlob } from './intent-form-schema'
import { globMatcher, toggle } from './intent-paths'

type Selected = { value: string; onChange: (text:string)=>void }
type Props = Selected & { label:string; files:string[] }
const search = (haystack:string, needle:string) => haystack.toLowerCase().includes(needle.trim().toLowerCase())

function SelectedItems({ value, onChange, files }:Selected & {files?:string[]}) {
  const selected = lines(value)
  const [expanded,setExpanded] = useState<string[]>([])
  return <div className="iw-selected">{selected.slice(0,200).map((p,i)=>{
    const matched = files?.filter(globMatcher(p))
    return <div key={p+i}>
      {matched ? <details onToggle={event=>{
        const show = event.currentTarget.open
        setExpanded(prev=>prev.includes(p)===show ? prev : toggle(prev,p))
      }}><summary><code>{p}</code> · {matched.length} matches</summary>
        {matched.length ? <div className="iw-matches">{expanded.includes(p) && matched.map(path=><code key={path}>{path}</code>)}</div> :
          <small>No matches in this preview. New files can match later.</small>}</details> : <code>{p}</code>}
      <button type="button" aria-label={'Remove '+p} onClick={()=>onChange(selected.filter((_,n)=>n!==i).join('\n'))}><X size={16}/></button>
    </div>
  })}</div>
}

export function PathPicker({label,files,value,onChange}:Props) {
  const [filter,setFilter] = useState('')
  const [open,setOpen] = useState<string[]>([])
  const [limit,setLimit] = useState(120)
  const selected = lines(value)
  const visible = useMemo(()=>{
    const rows = new Map<string,boolean>()
    for (const file of files) {
      if (!search(file,filter)) continue
      let parent = ''
      for (const part of file.split('/')) {
        const path:string = parent ? parent+'/'+part : part
        rows.set(path,path!==file)
        if (!filter && !open.includes(path)) break
        parent = path
      }
    }
    return Array.from(rows)
  },[files,filter,open])
  return <section className="iw-group">
    <h3>{label} <small>{selected.length} selected</small></h3>
    <input aria-label={'Search '+label} type="search" placeholder="Search files or folders" value={filter}
      onChange={e=>{setFilter(e.target.value); setLimit(120)}}/>
    <div className="iw-tree">
      {!visible.length && <p>{files.length ? 'No matching paths.' : 'No files to preview. You can still enter a path below.'}</p>}
      {visible.slice(0,limit).map(([path,folder])=>{
        const pattern = folder ? path+'/**' : path
        const expanded = !!filter || open.includes(path)
        return <div key={path} style={{paddingLeft:Math.min(path.split('/').length-1,10)*16}}>
          {folder && <button type="button" disabled={!!filter} aria-label={(expanded?'Collapse ':'Expand ')+path} aria-expanded={expanded}
            onClick={()=>setOpen(toggle(open,path))}>{expanded?<ChevronDown size={16}/>:<ChevronRight size={16}/>}</button>}
          <label title={path}><input type="checkbox" aria-label={pattern} checked={selected.includes(pattern)}
            disabled={!validGlob(pattern)||/[*?]/.test(path)||path.trim()!==path}
            onChange={()=>onChange(toggle(selected,pattern).join('\n'))}/>
            {folder?<Folder size={16}/>:<FileCode2 size={16}/>}<code>{path.split('/').at(-1)}</code></label>
        </div>
      })}
      {visible.length>limit && <button className="text-link" type="button" onClick={()=>setLimit(limit+120)}>Show more paths</button>}
    </div>
    <SelectedItems value={value} onChange={onChange} files={files}/>
    <details><summary>Advanced glob patterns</summary>
      <p>One path per line. Use * for a name, ? for one character and ** for nested folders. Paths are case sensitive.</p>
      <textarea aria-label={label} value={value} onChange={e=>onChange(e.target.value)}/>
    </details>
  </section>
}

export function Contracts({contracts,value,onChange}:Selected & {contracts:IntentTree['contracts']}) {
  const [filter,setFilter] = useState('')
  const selected = lines(value)
  const entries = contracts.map(c=>c.method+' '+c.route+' | '+c.path)
  const all = entries.length>0 && entries.every(item=>selected.includes(item))
  return <section className="iw-group">
    <h3>Protected API contracts</h3>
    {!entries.length ? <p>No supported OpenAPI operations found in the preview. Contract changes cannot be verified without a checked-in OpenAPI 3.0 JSON or YAML document.</p> :
      <><input type="search" aria-label="Search operations" placeholder="Search by method, route or file" value={filter} onChange={e=>setFilter(e.target.value)}/>
        <label className="iw-choice"><input type="checkbox" checked={all} onChange={()=>onChange((all?selected.filter(p=>!entries.includes(p)):[...new Set([...selected,...entries])]).join('\n'))}/>Select all {entries.length} listed operations</label>
        <div className="iw-tree">{entries.filter(item=>search(item,filter)).map(item=><label key={item}>
          <input type="checkbox" checked={selected.includes(item)} onChange={()=>onChange(toggle(selected,item).join('\n'))}/><code>{item}</code></label>)}</div></>}
    <SelectedItems value={value} onChange={onChange}/>
    <details><summary>Advanced operation selectors</summary>
      <textarea aria-label="Protected API contracts" value={value} onChange={e=>onChange(e.target.value)} placeholder="METHOD /route | repository-relative document path"/></details>
  </section>
}

export function TrustedTests({workspace,repo,fullName,branch,workflows,value,onChange}:Selected & {
  workspace:string; repo:string; fullName:string; branch:string; workflows:IntentOptions['workflows']
}) {
  const [id,setId] = useState(0)
  const [job,setJob] = useState('')
  const [artifact,setArtifact] = useState('')
  const selected = workflows.find(w=>w.id===id)
  const baseline = useQuery({queryKey:['intent-workflow',workspace,repo,branch,id],enabled:!!selected,
    queryFn:()=>api.workflowBaseline(workspace,repo,branch,id),retry:false,refetchOnWindowFocus:false})
  const data = baseline.data
  const entry = [id,selected?.path,data?.recipeSha256,job,artifact].join('|')
  const tests = lines(value)
  return <section className="iw-group">
    <h3>Required trusted tests <small>{tests.length?'Not verified':'Not configured'}</small></h3>
    <p>Only approved jobs verified against the pull request commit count. Review the baseline, pinned actions and commands before approval. Changes to verification files need separate review.</p>
    {workflows.length ? <label>GitHub Actions workflow<select value={id} onChange={e=>{setId(Number(e.target.value));setJob('');setArtifact('')}}>
      <option value={0}>Choose a workflow</option>{workflows.map(w=><option key={w.id} disabled={w.state!=='active'} value={w.id}>{w.name} · #{w.id} · {w.path} · {w.state}</option>)}</select></label>
      : <p>No workflows available. Configure GitHub Actions and grant the app Actions read access to discover jobs.</p>}
    {selected && (baseline.isLoading ? <p role="status">Reading baseline recipe and recent jobs…</p> : baseline.isError ?
      <p role="alert">Cannot read this workflow on the target branch. <button type="button" onClick={()=>void baseline.refetch()}>Retry</button></p> :
      data && <>
        <p>Baseline <code>{branch} @ {data.commitSha.slice(0,10)}</code>{data.runId && ' · Job examples from run #'+data.runId}</p>
        <a className="text-link" target="_blank" rel="noreferrer" href={'https://github.com/'+fullName+'/blob/'+data.commitSha+'/'+selected.path.split('/').map(encodeURIComponent).join('/')}>Review this recipe on GitHub ↗</a>
        {data.limitation && <p>{data.limitation}</p>}
        <div className="iw-grid"><label>Required job<select value={job} onChange={e=>setJob(e.target.value)}><option value="">Choose a job</option>{data.jobs.map(j=><option key={j}>{j}</option>)}</select></label>
        <label>Result artifact prefix<select value={artifact} onChange={e=>setArtifact(e.target.value)}><option value="">No artifact required</option>{data.artifactPrefixes.map(a=><option key={a}>{a}</option>)}</select></label></div>
        {!data.jobs.length && <label>Exact job name from the reviewed workflow<input value={job} onChange={e=>setJob(e.target.value)}/></label>}
        <button type="button" className="button outline" disabled={!job.trim()||job.includes('|')||tests.includes(entry)} onClick={()=>onChange([...tests,entry].join('\n'))}>Approve baseline and require job</button>
        <details><summary>Recipe SHA-256</summary><code>{data.recipeSha256}</code></details>
      </>)}
    {tests.map((test,i)=>{const fields=test.split('|');return <div className="iw-choice" key={i}><code>{fields[3]} · {fields[1]} {fields[4]}</code>
      <button aria-label={'Remove '+fields[3]} type="button" onClick={()=>onChange(tests.filter((_,n)=>n!==i).join('\n'))}><X size={16}/></button></div>})}
    <details><summary>Advanced workflow selectors</summary><p>Workflow ID | path | baseline SHA-256 | job | optional artifact prefix</p>
      <textarea aria-label="Required trusted tests" value={value} onChange={e=>onChange(e.target.value)}/></details>
  </section>
}
