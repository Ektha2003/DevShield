import { ChevronDown, Radio } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { api, type Analysis, type FileCoverage } from './api'

export function WebhookHistory({ workspace, repo }: { workspace: string; repo: string }) {
  const history = useQuery({
    queryKey: ['webhooks', workspace, repo],
    queryFn: () => api.webhooks(workspace, repo),
    refetchInterval: 30000,
  })
  if (history.isPending) return <small>Checking automatic sync…</small>
  if (history.isError || !history.data?.recent) return <p>Automatic sync history unavailable. Use manual sync if needed.</p>
  const { lastSuccess, recent } = history.data
  const latest = recent[0]
  const state = !latest ? 'No signed deliveries recorded' : latest.failureCode ? 'Delivery needs attention'
    : latest.processedAtUtc ? 'Latest delivery processed' : 'Processing delivery'
  return <details className="sync-history">
    <summary>
      <Radio size={17} aria-hidden="true"/>
      Automatic sync <span className={latest?.processedAtUtc && !latest.failureCode ? 'sync-processed' : ''}>{state}</span>
      <ChevronDown size={16} aria-hidden="true"/>
    </summary>
    <p>{lastSuccess ? 'Last successful delivery · ' + new Date(lastSuccess).toLocaleString() : 'No successful delivery recorded.'}</p>
    <p>Only accepted events appear here. Check GitHub App deliveries and signing settings for missing events.</p>
    {recent.map((row, i) => <div className="list-row" key={i}>
      <b>{row.eventType}</b><small>{new Date(row.createdAtUtc).toLocaleString()}</small>
      <span>{row.failureCode || (row.processedAtUtc ? 'Processed' : 'Queued')}</span>
      {row.attempts > 0 && <small>Attempts · {row.attempts}</small>}
      {row.nextAttemptAtUtc && !row.processedAtUtc && <small>Retry · {new Date(row.nextAttemptAtUtc).toLocaleString()}</small>}
    </div>)}
  </details>
}

function remedy(reason: string) {
  if (/csharp-unresolved/.test(reason)) return 'Inspect the calls below. External assemblies and cross-project symbols may require manual review.'
  if (/ambiguous|unresolved-local/.test(reason)) return 'Check the HTTP method and route against the controller and contract. Map remote consumers explicitly.'
  if (/contract|openapi/i.test(reason)) return 'Check that the approved OpenAPI document is present, valid and supported at both revisions.'
  if (/typescript/.test(reason)) return 'Check the trusted TypeScript analyzer installation and source syntax, then retry.'
  if (/limit|truncated|interrupted/.test(reason)) return 'Check scan limits, excluded directories and GitHub quotas. Narrow the scan or retry when capacity is available.'
  return 'Check repository access and the affected revision. Retry after fixing the reported issue or review unsupported code manually.'
}

function Inventory({ side, data }: { side: string; data?: FileCoverage | null }) {
  if (!data) return <p>{side} · File counts unavailable for this analysis.</p>
  const { inventory: counts } = data
  return <div className="rounded-lg border p-3">
    <strong>{side} revision</strong>
    <dl className="grid grid-cols-2 gap-x-3 text-sm">
      {Object.entries({ Discovered: counts.discovered, Eligible: counts.eligible, Indexed: data.analysed ?? 'Unknown',
        Excluded: counts.excluded, Unsupported: counts.unsupported, Failed: data.failed, Unread: data.unread })
        .map(([key, value]) => <div className="flex justify-between gap-1" key={key}><dt>{key}</dt><dd>{value}</dd></div>)}
    </dl>
  </div>
}

type CoverageSummary = Pick<NonNullable<Analysis['summary']>, 'baseFiles' | 'headFiles' | 'coverage' | 'stages'>
  & { risk: { requiredVerificationComplete: boolean } }

export function CoverageDetails({ analysis }: { analysis: { status: string; summary: CoverageSummary | null } }) {
  const summary = analysis.summary
  if (!summary) return <p>Coverage details unavailable · {analysis.status}</p>
  return <section className="grid gap-3">
    <h2>Coverage details · {analysis.status}</h2>
    <div className="grid gap-3 md:grid-cols-2">
      <Inventory side="Base" data={summary.baseFiles}/><Inventory side="Head" data={summary.headFiles}/>
    </div>
    <small>Counts cover observed files. Indexed files can still have unresolved references. A truncated tree may omit files.</small>
    {Object.entries(summary.stages ?? {}).map(([name, value]) =>
      <div className="flex justify-between gap-2" key={name}><b>{name}</b><span>{value}</span></div>)}
    {!summary.risk.requiredVerificationComplete && <p>Required verification incomplete. Review the IntentLock findings and required jobs.</p>}
    {!!summary.coverage?.length && <h3>Coverage gaps</h3>}
    {summary.coverage?.map(reason => {
      const [side, code] = reason.split(':')
      const data = side === 'Base' ? summary.baseFiles : side === 'Head' ? summary.headFiles : null
      return <details key={reason} className="break-words">
        <summary>{reason}</summary><p>{remedy(reason)}</p>
        {data?.issues.filter(issue => issue.reason === code).map((issue, i) =>
          <div key={i}><code>{issue.path}{issue.line ? ' · line ' + issue.line : ''}</code></div>)}
      </details>
    })}
  </section>
}
