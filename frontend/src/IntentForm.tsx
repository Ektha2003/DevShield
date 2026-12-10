import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { useForm } from 'react-hook-form'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, type User } from './api'
import { intentFormSchema, lines, type IntentFormValues } from './intent-form-schema'
import { useUi } from './store'

function useWorkspace(user: User) { const selected = useUi((state) => state.workspaceId); return user.workspaces.find((item) => item.id === selected) ?? user.workspaces[0] ?? { id: '', name: 'Workspace', role: 'Member' } }

export default function IntentForm({ user }: { user: User }) {
  const active = useWorkspace(user)
  const { id: editId } = useParams()
  const navigate = useNavigate()
  const cache = useQueryClient()
  const repos = useQuery({ queryKey: ['repositories', active.id], queryFn: () => api.repositories(active.id) })
  const current = useQuery({ queryKey: ['intent', active.id, editId], queryFn: () => api.intent(active.id, editId!), enabled: !!editId })
  const form = useForm<IntentFormValues>({
    resolver: zodResolver(intentFormSchema),
    defaultValues: { repositoryId: '', title: '', description: '', targetBranch: 'main', allowedPaths: '', protectedPaths: '', protectedContracts: '', requiredTests: '' },
  })
  useEffect(() => {
    if (!current.data) return
    const definition = current.data.definition
    form.reset({ repositoryId: current.data.repositoryId, title: current.data.title, description: current.data.description, targetBranch: current.data.targetBranch, allowedPaths: definition?.allowedPaths.join('\n') ?? '', protectedPaths: definition?.protectedPaths?.join('\n') ?? '', protectedContracts: definition?.protectedContracts?.map((rule) => `${rule.method} ${rule.selector} | ${rule.path}`).join('\n') ?? '', requiredTests: definition?.requiredTests?.map((test) => [test.workflowId, test.workflowPath, test.recipeSha256, test.job, test.artifactName ?? ''].join('|')).join('\n') ?? '' })
  }, [current.data, form])
  const save = useMutation({
    mutationFn: (values: IntentFormValues) => {
      const body = { title: values.title.trim(), description: values.description.trim(), targetBranch: values.targetBranch.trim(), pullRequestId: editId ? current.data?.pullRequestId : undefined, issueNumber: editId ? current.data?.issueNumber : undefined, definition: {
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
    onSuccess: async (_result, values) => { await cache.invalidateQueries({ queryKey: ['intents', active.id, values.repositoryId] }); await cache.invalidateQueries({ queryKey: ['intent', active.id, editId] }); navigate('/app/intents') },
  })
  const { register, handleSubmit, formState: { errors, isSubmitting } } = form
  return <div className="page"><header className="page-heading"><div><small>{editId ? 'NEW INTENT VERSION' : 'NEW INTENT'}</small><h1>{editId ? 'Edit intent' : 'Register intent'}</h1><p>{editId ? 'Saving changes creates a new version; previous versions remain in history.' : 'Create a draft with an explicit scope and verification contract.'}</p></div><Link className="button outline" to="/app/intents">Back to intents</Link></header>
    {editId && current.isPending ? <p role="status">Loading intent version…</p> : null}{current.isError && <p className="field-error">The selected intent version could not be loaded.</p>}
    <form className="panel form" onSubmit={handleSubmit((values) => save.mutateAsync(values))} noValidate>
      <label>Repository<select {...register('repositoryId')} disabled={!!editId}><option value="">Select repository</option>{repos.data?.items.map((repo) => <option key={repo.id} value={repo.id}>{repo.fullName}</option>)}</select>{errors.repositoryId && <small className="field-error">{errors.repositoryId.message}</small>}</label>
      <label>Title<input {...register('title')} placeholder="Fix checkout discount"/>{errors.title && <small className="field-error">{errors.title.message}</small>}</label>
      <label>Description<textarea {...register('description')} placeholder="Correct the percentage discount calculation."/>{errors.description && <small className="field-error">{errors.description.message}</small>}</label>
      <label>Target branch<input {...register('targetBranch')}/>{errors.targetBranch && <small className="field-error">{errors.targetBranch.message}</small>}</label>
      <label>Allowed paths<textarea {...register('allowedPaths')} placeholder={'src/Checkout/**\ntests/CheckoutTests.cs'}/><small>One repository-relative glob per line.</small>{errors.allowedPaths && <small className="field-error">{errors.allowedPaths.message}</small>}</label>
      <label>Protected paths<textarea {...register('protectedPaths')} placeholder={'src/Payments/**\nsrc/Authorization/**'}/><small>Changes to these paths are reported by IntentLock.</small></label>
      <label>Protected API contracts<textarea {...register('protectedContracts')} placeholder={'POST /api/orders/checkout | src/openapi.json'}/><small>One method, route and OpenAPI file per line, separated by |.</small></label>
      <label>Required trusted tests<textarea {...register('requiredTests')} placeholder={'123|.github/workflows/ci.yml|64-hex-recipe-sha256|Unit tests|test-results'}/><small>Each line: workflow ID | workflow path | recipe SHA-256 | job name | optional artifact name. Values must match a trusted workflow configured by the repository.</small></label>
      <button className="button primary" disabled={isSubmitting || save.isPending || repos.isPending || (editId ? current.isPending || current.isError : false)}>{save.isPending ? 'Saving…' : editId ? 'Save new version' : 'Save draft'}</button>
      {save.isError && <p className="field-error">The API could not save this draft. Review the server message and retry.</p>}
      {save.isSuccess && <p role="status">Draft saved. Review and activate it before enforceable checks.</p>}
    </form>
  </div>
}
