import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { actionError, api, type User } from './api'
import { Badge } from './components/ui'
import { useUi } from './store'

const types = ['AllowedPath', 'ProtectedPath', 'ProtectedMethodSignature', 'ProtectedApiContract', 'RequiredRegressionTest', 'ProtectedConfiguration', 'BehaviourAssertion'] as const
// Readable names and one-line explanations for the policy API's rule types. The API values stay unchanged.
const typeInfo: Record<(typeof types)[number], { label: string; help: string }> = {
  AllowedPath: { label: 'Allowed path', help: 'Changes inside this path are expected. Example: src/Checkout/**' },
  ProtectedPath: { label: 'Protected path', help: 'Any change to a matching file is reported. Example: src/Payments/**' },
  ProtectedMethodSignature: { label: 'Protected method signature', help: 'Reports a change to the signature of one method. Example: CheckoutService::Submit' },
  ProtectedApiContract: { label: 'Protected API endpoint', help: 'Reports a change to one OpenAPI operation, such as POST /api/checkout.' },
  RequiredRegressionTest: { label: 'Required regression test', help: 'A trusted GitHub Actions job must pass for the pull request head.' },
  ProtectedConfiguration: { label: 'Protected configuration value', help: 'Reports a change to one JSON value, selected with a JSON pointer.' },
  BehaviourAssertion: { label: 'Behaviour assertion', help: 'Checks a JSON value, an OpenAPI operation or a trusted test result on the pull request head.' },
}
function typeLabel(type: string) { return typeInfo[type as (typeof types)[number]]?.label ?? type }
function useWorkspace(user: User) { const selected = useUi((state) => state.workspaceId); return user.workspaces.find((item) => item.id === selected) ?? user.workspaces[0] }
function FieldError({ text }: { text: string }) { return <p className="field-error">{text}</p> }

export default function Rules({ user }: { user: User }) {
  const active = useWorkspace(user)
  const repos = useQuery({ queryKey: ['repositories', active?.id], queryFn: () => api.repositories(active!.id), enabled: !!active })
  const [repositoryId, setRepositoryId] = useState('')
  const id = repos.data?.items.find(item=>item.id===repositoryId)?.id ?? repos.data?.items[0]?.id ?? ''
  if (repos.isPending || repos.isError || !id) return <div className="page"><h1>Protection rules</h1>
    {repos.isPending ? <p role="status">Loading repositories…</p> : repos.isError ? <p role="alert">Could not load repositories.</p> :
      <Link className="button primary" to="/app/repositories">Connect a repository</Link>}</div>
  return <div className="page"><header className="page-heading"><div><small>REPOSITORY POLICY</small><h1>Protection rules</h1><p>Configure rules for one repository.</p></div></header>
    <label className="filter">Repository<select aria-label="Repository" value={id} onChange={event=>setRepositoryId(event.target.value)}>
      {repos.data.items.map(repo=><option key={repo.id} value={repo.id}>{repo.fullName}</option>)}
    </select></label>
    <PolicyEditor key={id} active={active} id={id}/>
  </div>
}

function PolicyEditor({active,id}:{active: User['workspaces'][number]; id: string}) {
  const cache = useQueryClient()
  const canEdit = active.role==='Reviewer' || active.role==='Owner'
  const list = useQuery({ queryKey: ['rules', active?.id, id], queryFn: () => api.rules(active!.id, id), enabled: !!active && !!id })
  const [ruleId, setRuleId] = useState('')
  const [title, setTitle] = useState('')
  const [type, setType] = useState<(typeof types)[number]>('ProtectedPath')
  const [severity, setSeverity] = useState('High')
  const [path, setPath] = useState('')
  const [selector, setSelector] = useState('')
  const [method, setMethod] = useState('GET')
  const [assertion, setAssertion] = useState('json-equals')
  const [expected, setExpected] = useState('')
  const [workflowId, setWorkflowId] = useState('')
  const [workflowPath, setWorkflowPath] = useState('.github/workflows/ci.yml')
  const [recipeSha256, setRecipeSha256] = useState('')
  const [job, setJob] = useState('')
  const [artifactName, setArtifactName] = useState('')
  const [error, setError] = useState('')
  let expectedValue: unknown
  if (expected.trim()) { try { expectedValue = JSON.parse(expected) as unknown } catch { expectedValue = undefined } }
  const test = { workflowId: Number(workflowId), workflowPath: workflowPath.trim(), recipeSha256: recipeSha256.trim(), job: job.trim(), artifactName: artifactName.trim() || null }
  const body = { title: title.trim(), rule: { type, severity, ...(type !== 'RequiredRegressionTest' && !(type==='BehaviourAssertion' && assertion==='test') && path.trim() ? { path: path.trim() } : {}), ...(['ProtectedConfiguration','ProtectedMethodSignature','ProtectedApiContract','BehaviourAssertion'].includes(type) && !(type==='BehaviourAssertion' && assertion==='test') && selector.trim() ? { selector: selector.trim() } : {}), ...(type==='ProtectedApiContract'||(type==='BehaviourAssertion' && assertion==='openapi-operation') ? { method } : {}), ...(type === 'BehaviourAssertion' || type === 'RequiredRegressionTest' ? { test: type === 'RequiredRegressionTest' || assertion === 'test' ? test : undefined } : {}), ...(type === 'BehaviourAssertion' ? { assertion, ...(assertion === 'json-equals' ? { expected: expectedValue } : {}) } : {}) } }
  // Clears every field, so a cancelled or saved edit never leaves values from another rule behind.
  function resetForm() { setRuleId(''); setTitle(''); setType('ProtectedPath'); setSeverity('High'); setPath(''); setSelector(''); setMethod('GET'); setAssertion('json-equals'); setExpected(''); setWorkflowId(''); setWorkflowPath('.github/workflows/ci.yml'); setRecipeSha256(''); setJob(''); setArtifactName(''); setError('') }
  const save = useMutation({ mutationFn: () => ruleId ? api.updateRule(active!.id, ruleId, body) : api.createRule(active!.id, id, body), onSuccess: async () => { setError(''); await cache.invalidateQueries({ queryKey: ['rules', active?.id, id] }); resetForm() }, onError: cause => setError(actionError(cause,'The policy API could not save this rule. Check the fields and try again.')) })
  const remove = useMutation({ mutationFn: (targetId: string) => api.deleteRule(active!.id, targetId), onSuccess: async (_result, targetId) => { await cache.invalidateQueries({ queryKey: ['rules', active?.id, id] }); if (targetId === ruleId) resetForm() }, onError: cause => setError(actionError(cause, 'The policy API could not remove this rule.')) })
  function edit(id: string) { const row = list.data?.find((item) => item.id === id); if (!row) return; setRuleId(id); setTitle(row.title); setType(row.rule.type as (typeof types)[number]); setSeverity(row.rule.severity ?? 'High'); setPath(row.rule.path ?? ''); setSelector(row.rule.selector ?? ''); setMethod(row.rule.method ?? 'GET'); setAssertion(row.rule.assertion ?? 'json-equals'); setExpected(row.rule.expected === undefined ? '' : JSON.stringify(row.rule.expected)); setWorkflowId(String(row.rule.test?.workflowId ?? '')); setWorkflowPath(row.rule.test?.workflowPath ?? '.github/workflows/ci.yml'); setRecipeSha256(row.rule.test?.recipeSha256 ?? ''); setJob(row.rule.test?.job ?? ''); setArtifactName(row.rule.test?.artifactName ?? '') }
  return <>{canEdit && <section className="panel"><h2>{ruleId ? 'Edit rule' : 'Add rule'}</h2><form className="form rule-form" onSubmit={(event) => { event.preventDefault(); const needsPath = type !== 'RequiredRegressionTest' && !(type === 'BehaviourAssertion' && assertion === 'test'); const needsSelector = type === 'ProtectedConfiguration' || type === 'ProtectedApiContract' || type === 'ProtectedMethodSignature' || (type === 'BehaviourAssertion' && assertion !== 'test'); const needsTest = type === 'RequiredRegressionTest' || (type === 'BehaviourAssertion' && assertion === 'test'); const validTest = !needsTest || (test.workflowId > 0 && test.workflowPath.startsWith('.github/workflows/') && /^[a-fA-F0-9]{64}$/.test(test.recipeSha256) && !!test.job); const validExpected = type !== 'BehaviourAssertion' || assertion !== 'json-equals' || (expectedValue !== undefined && typeof expectedValue !== 'object'); if (!id || !title.trim() || (needsPath && !path.trim()) || (needsSelector && !selector.trim()) || !validTest || !validExpected) { setError('Complete the path, operation, scalar or trusted workflow fields before saving.'); return } save.mutate() }}>
      <label>Rule name<input value={title} onChange={(event) => setTitle(event.target.value)} required maxLength={160}/></label>
      <div className="field-with-help"><label>Rule type<select value={type} aria-describedby="rule-type-help" onChange={(event) => setType(event.target.value as (typeof types)[number])}>{types.map((item) => <option key={item} value={item}>{typeInfo[item].label}</option>)}</select></label><small id="rule-type-help" className="field-help">{typeInfo[type].help}</small></div>
      <label>Severity<select value={severity} onChange={(event) => setSeverity(event.target.value)}>{['Info', 'Low', 'Medium', 'High', 'Critical'].map((item) => <option key={item}>{item}</option>)}</select></label>
      {type !== 'RequiredRegressionTest' && !(type==='BehaviourAssertion' && assertion==='test') && <label>{type === 'ProtectedApiContract' || (type === 'BehaviourAssertion' && assertion === 'openapi-operation') ? 'OpenAPI document path' : type === 'ProtectedMethodSignature' ? 'Source file path' : 'Repository-relative path'}<input value={path} onChange={(event) => setPath(event.target.value)} placeholder={type === 'ProtectedMethodSignature' ? 'src/CheckoutService.cs' : type === 'ProtectedApiContract' || assertion === 'openapi-operation' ? 'src/openapi.json' : 'src/Checkout/**'} required/></label>}
      {type === 'ProtectedConfiguration' && <label>JSON pointer<input value={selector} onChange={event=>setSelector(event.target.value)} placeholder="/checkout/enabled" required/></label>}
      {type === 'ProtectedMethodSignature' && <label>Symbol selector<input value={selector} onChange={(event) => setSelector(event.target.value)} placeholder="CheckoutService::Submit" required/></label>}
      {(type === 'ProtectedApiContract' || (type === 'BehaviourAssertion' && assertion === 'openapi-operation')) && <><label>HTTP method<select value={method} onChange={(event) => setMethod(event.target.value)}>{['GET', 'POST', 'PUT', 'PATCH', 'DELETE'].map((item) => <option key={item}>{item}</option>)}</select></label><label>OpenAPI route selector<input value={selector} onChange={(event) => setSelector(event.target.value)} placeholder="/api/checkout" required/></label></>}
      {type === 'BehaviourAssertion' && <><label>Executable assertion<select value={assertion} onChange={(event) => setAssertion(event.target.value)}><option value="json-equals">JSON scalar equality</option><option value="openapi-operation">OpenAPI operation exists</option><option value="test">Trusted workflow test</option></select></label>{assertion === 'json-equals' && <label>JSON pointer<input value={selector} onChange={(event) => setSelector(event.target.value)} placeholder="/checkout/enabled" required/></label>}{assertion === 'json-equals' && <label>Expected JSON scalar<input value={expected} onChange={(event) => setExpected(event.target.value)} placeholder={'true, 2 or "value"'} required/></label>}</>}
      {(type === 'RequiredRegressionTest' || (type === 'BehaviourAssertion' && assertion === 'test')) && <><label>Trusted workflow ID<input type="number" min="1" value={workflowId} onChange={(event) => setWorkflowId(event.target.value)} required/></label><label>Workflow path<input value={workflowPath} onChange={(event) => setWorkflowPath(event.target.value)} required/></label><label>Trusted recipe SHA-256<input value={recipeSha256} onChange={(event) => setRecipeSha256(event.target.value)} placeholder="64 hexadecimal characters" required/></label><label>Required job name<input value={job} onChange={(event) => setJob(event.target.value)} required/></label><label>Artifact name (optional)<input value={artifactName} onChange={(event) => setArtifactName(event.target.value)}/></label></>}
      <div className="form-actions"><button className="button primary" disabled={save.isPending}>{save.isPending ? 'Saving…' : ruleId ? 'Save changes' : 'Create rule'}</button>{ruleId && <button type="button" className="button outline" onClick={resetForm}>Cancel edit</button>}</div>
      {error && <FieldError text={error}/>}</form></section>}
    <section className="panel"><h2>Configured rules</h2>{list.isPending ? <p role="status">Loading rules…</p> : list.isError ? <FieldError text="Rules are unavailable for this repository."/> : list.data?.length ? list.data.map((rule) => <div className="list-row" key={rule.id}><Badge tone="Info" title={rule.rule.type}>{typeLabel(rule.rule.type)}</Badge><b>{rule.title}</b><small>{rule.rule.severity} severity · policy v{rule.policyVersion}</small>{canEdit && <><button className="button outline small" onClick={() => edit(rule.id)}>Edit</button><button className="button outline small" disabled={remove.isPending} onClick={() => { if (window.confirm(`Delete rule “${rule.title}”?`)) remove.mutate(rule.id) }}>Delete</button></>}</div>) : <div className="empty"><b>No protection rules</b><small>Create a deterministic rule above.</small></div>}</section>
  </>
}
