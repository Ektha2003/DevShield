export type LayoutEdge = { sourceId: string; targetId: string }
export type Position = { x: number; y: number }

export const COLUMN_WIDTH = 280
export const ROW_HEIGHT = 130

// Places nodes in columns by their distance along the edges, so a dependency chain reads left to right.
// Roots are nodes with no incoming edge among the visible nodes; nodes only reachable through a cycle
// start their own column 0 chain. Rows keep the input order within each column.
export function layeredPositions(nodeIds: string[], edges: LayoutEdge[]): Map<string, Position> {
  const visible = new Set(nodeIds)
  const outgoing = new Map<string, string[]>()
  const incoming = new Map<string, number>()
  for (const edge of edges) {
    if (!visible.has(edge.sourceId) || !visible.has(edge.targetId) || edge.sourceId === edge.targetId) continue
    outgoing.set(edge.sourceId, [...(outgoing.get(edge.sourceId) ?? []), edge.targetId])
    incoming.set(edge.targetId, (incoming.get(edge.targetId) ?? 0) + 1)
  }

  const level = new Map<string, number>()
  const walk = (start: string[]) => {
    const queue = [...start]
    for (const id of start) level.set(id, 0)
    for (let index = 0; index < queue.length; index++) {
      const current = queue[index]
      for (const next of outgoing.get(current) ?? []) {
        if (level.has(next)) continue
        level.set(next, level.get(current)! + 1)
        queue.push(next)
      }
    }
  }
  walk(nodeIds.filter((id) => !incoming.get(id)))
  for (const id of nodeIds) if (!level.has(id)) walk([id])

  const rows = new Map<number, number>()
  const positions = new Map<string, Position>()
  for (const id of nodeIds) {
    const column = level.get(id) ?? 0
    const row = rows.get(column) ?? 0
    rows.set(column, row + 1)
    positions.set(id, { x: column * COLUMN_WIDTH, y: row * ROW_HEIGHT })
  }
  return positions
}
