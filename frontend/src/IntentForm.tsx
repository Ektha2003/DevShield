import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { actionError, api, type User } from './api'
import { intentFormSchema, lines, type IntentFormValues } from './intent-form-schema'
import { useUi } from './store'

function useWorkspace(user: User) { const selected = useUi((state) => state.workspaceId); return user.workspaces.find((item) => item.id === selected) ?? user.workspaces[0] ?? { id: '', name: 'Workspace', role: 'Member' } }

export default function IntentForm({ user }: { user: User }) {
  const active = useWorkspace(user)
  const { id: editId } = useParams()
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const cache = useQueryClient()
  const repos = useQuery({ queryKey: ['repositories', active.id], queryFn: () => api.repositories(active.id) })
  const current = useQuery({ queryKey: ['intent', active.id, editId], queryFn: () => api.intent(active.id, editId!), enabled: !!editId })
  const form = useForm<IntentFormValues>({
    resolver: zodResolver(intentFormSchema),
    defaultValues: { repositoryId: params.get('repositoryId') ?? '', pullRequestId: '', issueNumber: '', title: '', description: '', targetBranch: 'main', allowedPaths: '', protectedPaths: '', protectedContracts: '', requiredTests: '' },
  })
  const repositoryId = useWatch({ control: form.control, name: 'repositoryId' })
  const pulls = useQuery({
    queryKey: ['pulls', active.id, repositoryId], enabled: !!repositoryId,
    queryFn: () => api.pulls(active.id, repositoryId),
  })
  const initializedIntent = useRef<string | undefined>(undefined)
  const initialRepository = useRef(params.get('repositoryId'))
  useEffect(() => {
    if (editId || !initialRepository.current) return
    const repo = repos.data?.items.find(r => r.id === initialRepository.current)
    if (repo) {
      initialRepository.current = null
      form.setValue('repositoryId', repo.id)
      if (!form.getFieldState('targetBranch').isDirty && !form.getValues('pullRequestId')) {
        form.setValue('targetBranch', repo.defaultBranch)
      }
    }
  }, [repos.data, editId, form])
  useEffect(() => {
    if (!editId) { initializedIntent.current = undefined; return }
    if (!current.data || initializedIntent.current === editId) return
    initializedIntent.current = editId
    const definition = current.data.definition
    form.reset({ repositoryId: current.data.repositoryId, pullRequestId: current.data.pullRequestId ?? '', issueNumber: current.data.issueNumber?.toString() ?? '', title: current.data.title, description: current.data.description, targetBranch: current.data.targetBranch, allowedPaths: definition?.allowedPaths.join('\n') ?? '', protectedPaths: definition?.protectedPaths?.join('\n') ?? '', protectedContracts: definition?.protectedContracts?.map((rule) => `${rule.method} ${rule.selector} | ${rule.path}`).join('\n') ?? '', requiredTests: definition?.requiredTests?.map((test) => [test.workflowId, test.workflowPath, test.recipeSha256, test.job, test.artifactName ?? ''].join('|')).join('\n') ?? '' })
  }, [current.data, editId, form])
  const save = useMutation({
    mutationFn: (values: IntentFormValues) => {
      const body = { title: values.title.trim(), description: values.description.trim(), targetBranch: values.targetBranch.trim(), pullRequestId: values.pullRequestId || null, issueNumber: values.issueNumber ? Number(values.issueNumber) : null, definition: {
        allowedPaths: lines(values.allowedPaths), protectedPaths: lines(values.protectedPaths),
        protectedContracts: lines(values.protectedContracts).map((entry) => {
          const [operation, path = ''] = entry.split('|').map((part) => part.trim())
          const [method, ...route] = operation.split(/\s+/)
          return { type: 'ProtectedApiContract', path, method: method.toUpperCase(), selector: route.join(' ') }
        }),
        requiredTests: lines(values.requiredTests).map((entry) => {
          const [workflowId, workflowPath, recipeSha256, ...job] = entry.split('|').map((part) => part.trim())
          return { workflowId: Number(workflowId), workflowPath, recipeSha256, job: job[0] ?? '', artifactName: job[1] || null }
        }),
        behaviourAssertions: editId ? current.data?.definition?.behaviourAssertions ?? [] : [],
        severity: editId ? current.data?.definition?.severity : undefined,
      } }
      return editId ? api.updateIntent(active.id, editId, body) : api.createIntent(active.id, values.repositoryId, body)
    },
    onSuccess: async (_result, values) => { await cache.invalidateQueries({ queryKey: ['intents', active.id, values.repositoryId] }); await cache.invalidateQueries({ queryKey: ['intent', active.id, editId] }); navigate('/app/intents?repositoryId=' + values.repositoryId) },
  })
  const { register, handleSubmit, formState: { errors, isSubmitting } } = form
  return <div className="page"><header className="page-heading"><div><small>{editId ? 'NEW INTENT VERSION' : 'NEW INTENT'}</small><h1>{editId ? 'Edit intent' : 'Register intent'}</h1><p>{editId ? 'Saving changes creates a new version; previous versions remain in history.' : 'Create a draft with an explicit scope and verification contract.'}</p></div><Link className="button outline" to="/app/intents">Back to intents</Link></header>
    {editId && current.isPending ? <p role="status">Loading intent version…</p> : null}{current.isError && <p className="field-error">The selected intent version could not be loaded.</p>}
    {repos.isError ? <p role="alert">Could not load repositories.</p> : !repos.isPending && !repos.data?.items.length ?
      <Link className="button primary" to="/app/repositories">Connect a repository</Link> :
    <form className="panel form" onSubmit={handleSubmit((values) => save.mutate(values))} noValidate>
      <label>Repository<select value={repositoryId} {...register('repositoryId', { onChange: event => {
        form.setValue('pullRequestId', '')
        form.setValue('issueNumber', '')
        form.setValue('targetBranch', repos.data?.items.find(r => r.id === event.target.value)?.defaultBranch ?? 'main')
      } })} disabled={!!editId}><option value="">Select repository</option>{repos.data?.items.map((repo) => <option key={repo.id} value={repo.id}>{repo.fullName}</option>)}</select>{errors.repositoryId && <small className="field-error">{errors.repositoryId.message}</small>}</label>
      <p>Link a pull request or issue. Activation requires an open pull request on the target branch.</p>
      <label>Pull request<select {...register('pullRequestId', { onChange: event => {
        const pull = pulls.data?.find(p => p.id === event.target.value)
        if (pull?.targetBranch) form.setValue('targetBranch', pull.targetBranch)
      } })} disabled={!repositoryId || !!current.data?.pullRequestId}>
        <option value="">Choose an open pull request</option>
        {current.data?.pullRequestId && !pulls.data?.some(p=>p.id===current.data?.pullRequestId) &&
          <option value={current.data.pullRequestId}>Previously linked pull request</option>}
        {pulls.data?.map(p=><option key={p.id} value={p.id}>#{p.number} · {p.title}</option>)}
      </select></label>
      {errors.pullRequestId && <small role="alert" className="field-error">{errors.pullRequestId.message}</small>}
      {repositoryId && (pulls.isError || pulls.data?.length===0) && <Link className="text-link" to="/app/pull-requests">Check and sync pull requests</Link>}
      <label>GitHub issue number<input inputMode="numeric" {...register('issueNumber')} placeholder="For example, 42"/></label>
      {errors.issueNumber && <small role="alert" className="field-error">{errors.issueNumber.message}</small>}
      <label>Title<input {...register('title')} placeholder="Fix checkout discount"/>{errors.title && <small className="field-error">{errors.title.message}</small>}</label>
      <label>Description<textarea {...register('description')} placeholder="Correct the percentage discount calculation."/>{errors.description && <small className="field-error">{errors.description.message}</small>}</label>
      <label>Target branch<input {...register('targetBranch')}/>{errors.targetBranch && <small className="field-error">{errors.targetBranch.message}</small>}</label>
      <label>Allowed paths<textarea {...register('allowedPaths')} placeholder={'src/Checkout/**\ntests/CheckoutTests.cs'}/><small>One repository-relative glob per line.</small>{errors.allowedPaths && <small className="field-error">{errors.allowedPaths.message}</small>}</label>
      <label>Protected paths<textarea {...register('protectedPaths')} placeholder={'src/Payments/**\nsrc/Authorization/**'}/><small>Changes to these paths are reported by IntentLock.</small></label>
      <label>Protected API contracts<textarea {...register('protectedContracts')} placeholder={'POST /api/orders/checkout | src/openapi.json'}/><small>One method, route and OpenAPI file per line, separated by |.</small></label>
      {errors.protectedContracts && <small role="alert" className="field-error">{errors.protectedContracts.message}</small>}
      <label>Required trusted tests<textarea {...register('requiredTests')} placeholder={'123|.github/workflows/ci.yml|64-hex-recipe-sha256|Unit tests|test-results'}/><small>Each line: workflow ID | workflow path | recipe SHA-256 | job name | optional artifact name. Values must match a trusted workflow configured by the repository.</small></label>
      {errors.requiredTests && <small role="alert" className="field-error">{errors.requiredTests.message}</small>}
      <button className="button primary" disabled={isSubmitting || save.isPending || repos.isPending || (editId ? current.isPending || current.isError : false)}>{save.isPending ? 'Saving…' : editId ? 'Save new version' : 'Save draft'}</button>
      {save.isError && <p className="field-error">{actionError(save.error, 'Could not save this draft. Check repository access and retry.')}</p>}
      {save.isSuccess && <p role="status">Draft saved. Review and activate it before enforceable checks.</p>}
    </form>}
  </div>
}
