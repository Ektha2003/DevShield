import { useId, useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDown, ExternalLink, FileText, GitBranch, GitCommitHorizontal, GitPullRequest, Play } from 'lucide-react'
import { actionError, api, type Pull } from './api'

type Props = { pull: Pull; workspace: string; repoName?: string }

export default function PullRequestCard({ pull, workspace, repoName }: Props) {
  const cache = useQueryClient()
  const navigate = useNavigate()
  const [expanded, setExpanded] = useState(false)
  const panelId = useId()
  const toggle = useRef<HTMLButtonElement>(null)
  const info = useQuery({
    queryKey: ['pull', workspace, pull.id, pull.headSha],
    queryFn: () => api.pullDetail(workspace, pull.id),
    enabled: expanded,
    // A completed workflow can replace the active report without changing the head.
    refetchInterval: expanded ? 15000 : false,
    refetchOnMount: 'always',
  })
  const analyze = useMutation({
    mutationFn: () => api.analyze(workspace, pull.id),
    onSuccess: run => {
      void cache.invalidateQueries({ queryKey: ['analyses', workspace] })
      void cache.invalidateQueries({ queryKey: ['pull', workspace, pull.id] })
      if (run) navigate('/app/analyses/' + run.id)
    },
  })

  // A list item doesn't include its report ID. Fetch only when the user asks.
  const isCurrent = (data: typeof info.data) => data?.headSha === pull.headSha && !data.closedAtUtc
  const latest = useMutation({
    mutationFn: async () => {
      const result = await info.refetch({ cancelRefetch: false })
      return result.isSuccess && isCurrent(result.data) ? result.data.activeAnalysisId : null
    },
  })
  const openLatest = () => latest.mutate(undefined, {
    onSuccess: id => {
      if (id) navigate('/app/analyses/' + id)
      else setExpanded(true)
    },
  })
  const detail = info.data
  const loading = info.isPending
  const reportId = expanded && !loading && info.isSuccess && isCurrent(detail) && detail?.activeAnalysisId
  const reportLabel = <><FileText size={17} aria-hidden="true"/>Latest report</>

  return <article className="pr-card" onKeyDown={event => {
    if (event.key === 'Escape' && expanded) {
      setExpanded(false)
      toggle.current?.focus()
    }
  }}>
    <div className="pr-summary">
      <div className="pr-identity">
        <span className="pr-icon"><GitPullRequest size={21} aria-hidden="true"/></span>
        <div>
          <h3><span>#{pull.number}</span> {pull.title}</h3>
          <div className="pr-meta">
            <span><GitBranch size={15} aria-hidden="true"/>{pull.targetBranch || 'Target unavailable'}</span>
            <span><GitCommitHorizontal size={17} aria-hidden="true"/>Head <code>{pull.headSha.slice(0,9)}</code></span>
          </div>
        </div>
      </div>
      <div className="pr-actions">
        <button ref={toggle} className="button outline pr-toggle" aria-controls={panelId}
          aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
          Details <ChevronDown size={16} aria-hidden="true"/>
        </button>
        {repoName && <a className="button outline" href={'https://github.com/' + repoName + '/pull/' + pull.number}
          target="_blank" rel="noreferrer">View on GitHub <ExternalLink size={16} aria-hidden="true"/></a>}
        {reportId
          ? <Link className="button pr-report" to={'/app/analyses/' + reportId} onClick={event=>{
            if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
            event.preventDefault()
            if (!latest.isPending) openLatest()
          }}>{latest.isPending ? 'Checking…' : reportLabel}</Link>
          : <button className="button pr-report" disabled={latest.isPending || (expanded && !info.isError)}
              onClick={openLatest}>{latest.isPending ? 'Checking…' : reportLabel}</button>}
        <button className="button primary" disabled={analyze.isPending} onClick={() => analyze.mutate()}>
          <Play size={16} aria-hidden="true"/>{analyze.isPending ? 'Queueing…' : 'Analyze'}
        </button>
      </div>
    </div>
    <div id={panelId} className="pr-dropdown" hidden={!expanded}>
      {expanded && (loading ? <div role="status">Loading pull request…</div> :
        info.isError ? <div role="alert">Pull request details are unavailable. <button className="text-link" onClick={() => void info.refetch()}>Retry</button></div> :
        !detail || !isCurrent(detail) ? <div role="status">Pull request changed. Refresh the list to see the current revision.</div> :
        <dl>
          <div><dt>Target branch</dt><dd>{detail.targetBranch || 'Unavailable'}</dd></div>
          <div><dt>Base commit</dt><dd><code>{detail.baseSha.slice(0,9)}</code></dd></div>
          <div><dt>Head commit</dt><dd><code>{detail.headSha.slice(0,9)}</code></dd></div>
          <div><dt>Analysis status</dt><dd>{reportId ? 'Analysis available' : 'No analysis yet'}</dd></div>
        </dl>)}
    </div>
    {analyze.isError && <p className="field-error" role="alert">{actionError(analyze.error, 'Could not start analysis. Refresh the pull request and retry.')}</p>}
  </article>
}
