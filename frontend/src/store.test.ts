import { describe, expect, it, vi } from 'vitest'

describe('theme preference', () => {
  it('starts in light mode when no preference has been saved', async () => {
    localStorage.removeItem('devshield-theme')
    vi.resetModules()
    const { useUi } = await import('./store')
    expect(useUi.getState().light).toBe(true)
  })

  it('preserves an explicitly saved dark preference', async () => {
    localStorage.setItem('devshield-theme', 'dark')
    vi.resetModules()
    const { useUi } = await import('./store')
    expect(useUi.getState().light).toBe(false)
  })
})
