import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { ReactFlow, Background, Controls, MiniMap, Position as HandleSide, type Edge, type Node } from '@xyflow/react'
import { api, type RippleGraph } from './api'
import { layeredPositions } from './graph-layout'
import { useUi } from './store'

function useWorkspace(user: { workspaces: { id: string; name: string; role: string }[] }) { const selected = useUi((state) => state.workspaceId); return user.workspaces.find((item) => item.id === selected) ?? user.workspaces[0] }
const MAX_VISIBLE_NODES = 250
const EMPTY_NODES: RippleGraph['nodes'] = []
const EMPTY_PATHS: RippleGraph['paths'] = []


export default function DependencyGraph({ user }: { user: { workspaces: { id: string; name: string; role: string }[] } }) {
  const active = useWorkspace(user)
  const { id = '' } = useParams()
  const result = useQuery({ queryKey: ['graph', active?.id, id], queryFn: () => api.graph(active!.id, id), enabled: !!active })
  const [search, setSearch] = useState('')
  const [kind, setKind] = useState('All node types')
  const [affectedOnly, setAffectedOnly] = useState(false)
  const [selectedId, setSelectedId] = useState('')
  const paths = result.data?.graph.paths ?? EMPTY_PATHS
  const allNodes = result.data?.graph.nodes ?? EMPTY_NODES
  const kinds = useMemo(() => ['All node types', ...Array.from(new Set(allNodes.map((node) => node.kind))).sort()], [allNodes])
  const affected = useMemo(()=>new Set(paths.flatMap(path=>[path.rootId,path.nodeId,...path.steps.flatMap(step=>[step.sourceId,step.targetId])])),[paths])
  const matches = useMemo(() => allNodes.filter((node) => (!search || `${node.label} ${node.path ?? ''} ${node.project ?? ''}`.toLowerCase().includes(search.toLowerCase())) && (kind === 'All node types' || node.kind === kind) && (!affectedOnly || affected.has(node.id))), [allNodes, search, kind, affectedOnly, affected])
  const visibleNodes = matches.slice(0, MAX_VISIBLE_NODES)
  const visibleIds = new Set(visibleNodes.map((node) => node.id))
  const positions = layeredPositions(visibleNodes.map((node) => node.id), result.data?.graph.edges ?? [])
  const nodes: Node[] = visibleNodes.map((node) => {
    const highlighted = affected.has(node.id)
    return { id: node.id, position: positions.get(node.id) ?? { x: 0, y: 0 }, sourcePosition: HandleSide.Right, targetPosition: HandleSide.Left, data: { label: <div className={'graph-node ' + (highlighted ? 'affected' : '')}><small>{node.kind}</small><b>{node.label}</b><code>{node.path || node.project || node.side}</code></div> }, style: { width: 210, border: highlighted ? '2px solid var(--accent)' : '1px solid var(--line)', background: 'var(--surface)', color: 'var(--text)', borderRadius: 10, padding: 8 } }
  })
  const edges: Edge[] = (result.data?.graph.edges ?? []).filter((edge) => visibleIds.has(edge.sourceId) && visibleIds.has(edge.targetId)).map((edge, index) => ({ id: String(index), source: edge.sourceId, target: edge.targetId, label: edge.kind, style: { stroke: 'var(--accent)' }, labelBgStyle: { fill: 'var(--surface)' }, labelStyle: { fill: 'var(--text)', fontSize: 12 } }))
  const selected = allNodes.find((node) => node.id === selectedId)
  return <div className="page"><Link className="text-link back-link" to={'/app/analyses/' + id}>← Back to the analysis report</Link><header className="page-heading"><div><small>CODERIPPLE · DEPENDENCY GRAPH</small><h1>Impact paths</h1><p>Bounded dependency graph returned by this analysis. Arrows read left to right; highlighted nodes are on an impact path.</p></div></header>
    {result.isPending ? <div role="status" className="loading">Loading dependency graph…</div> : result.isError ? <p className="missing">Graph data is unavailable for this analysis.</p> : <section className="graph panel"><div className="graph-toolbar"><input aria-label="Search graph" placeholder="Search node, file or project" value={search} onChange={(event) => setSearch(event.target.value)}/><select aria-label="Filter node type" value={kind} onChange={(event) => setKind(event.target.value)}>{kinds.map((item) => <option key={item}>{item}</option>)}</select><label className="checkbox-label"><input type="checkbox" checked={affectedOnly} onChange={(event) => setAffectedOnly(event.target.checked)}/> Impact paths only</label><span>{visibleNodes.length}/{allNodes.length} nodes{matches.length > MAX_VISIBLE_NODES && " · narrow the filter to see more"} · {edges.length} edges</span></div>
      {visibleNodes.length ? <div className="flow"><ReactFlow nodes={nodes} edges={edges} fitView onNodeClick={(_event, node) => setSelectedId(node.id)}><Background color="var(--line)" gap={20}/><Controls/><MiniMap nodeColor={(node) => affected.has(node.id) ? '#f59e0b' : '#6366f1'}/></ReactFlow></div> : <div className="empty"><b>No nodes match these filters</b><small>Clear the search or select another node type.</small></div>}
      <div className="graph-details"><p>Impact paths: {paths.length} · {result.data.graph.truncated ? 'graph truncated at the configured bound' : 'bounded graph complete'}</p>{selected && <article><small>SELECTED NODE · {selected.kind}</small><b>{selected.label}</b><code>{selected.path ?? selected.project ?? selected.side}</code><span>{result.data.graph.edges.filter((edge) => edge.sourceId === selected.id || edge.targetId === selected.id).length} direct relationships in this response</span></article>}</div>
    </section>}
  </div>
}
