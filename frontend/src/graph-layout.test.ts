import { describe, expect, it } from 'vitest'
import { COLUMN_WIDTH, ROW_HEIGHT, layeredPositions } from './graph-layout'

describe('layeredPositions', () => {
  it('places a dependency chain in successive columns', () => {
    const positions = layeredPositions(['a', 'b', 'c'], [{ sourceId: 'a', targetId: 'b' }, { sourceId: 'b', targetId: 'c' }])
    expect(positions.get('a')).toEqual({ x: 0, y: 0 })
    expect(positions.get('b')).toEqual({ x: COLUMN_WIDTH, y: 0 })
    expect(positions.get('c')).toEqual({ x: 2 * COLUMN_WIDTH, y: 0 })
  })

  it('stacks siblings in rows and ignores edges to hidden nodes', () => {
    const positions = layeredPositions(['root', 'left', 'right'], [
      { sourceId: 'root', targetId: 'left' }, { sourceId: 'root', targetId: 'right' }, { sourceId: 'root', targetId: 'hidden' },
    ])
    expect(positions.get('left')).toEqual({ x: COLUMN_WIDTH, y: 0 })
    expect(positions.get('right')).toEqual({ x: COLUMN_WIDTH, y: ROW_HEIGHT })
  })

  it('still positions every node of a cycle', () => {
    const positions = layeredPositions(['x', 'y'], [{ sourceId: 'x', targetId: 'y' }, { sourceId: 'y', targetId: 'x' }])
    expect(positions.size).toBe(2)
    expect(positions.get('x')).toEqual({ x: 0, y: 0 })
    expect(positions.get('y')).toEqual({ x: COLUMN_WIDTH, y: 0 })
  })
})
