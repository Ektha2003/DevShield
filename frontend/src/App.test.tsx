import { afterEach, describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import App from './App'

vi.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: class {
    withUrl() { return this }
    withAutomaticReconnect() { return this }
    configureLogging() { return this }
    build() { return { on: vi.fn(), start: vi.fn().mockResolvedValue(undefined), stop: vi.fn().mockResolvedValue(undefined) } }
  },
  LogLevel: { Warning: 2 },
}))

afterEach(() => {
  vi.unstubAllGlobals()
  window.history.replaceState({}, '', '/')
})

describe('public landing page', () => {
  it('shows product engines, privacy information and GitHub sign-in', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 401 })))
    render(<App/>)
    expect(await screen.findByRole('heading', { name: /ship changes/i })).toBeInTheDocument()
    expect(screen.getByText('IntentLock')).toBeInTheDocument()
    expect(screen.getByText('CodeRipple')).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: /sign in with github/i }).at(-1)).toHaveAttribute('href', '/api/v1/auth/github')
  })

  it('opens the workspace after a valid session lookup', async () => {
    const user = userEvent.setup()
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
      const path = String(input)
      if (path === '/api/v1/auth/me') {
        return new Response(JSON.stringify({ id: 'user-1', login: 'dev', displayName: null, workspaces: [{ id: 'workspace-1', name: 'Personal', role: 'Owner' }] }), { status: 200 })
      }
      if (path.startsWith('/api/v1/dashboard/summary')) {
        return new Response(JSON.stringify({ total: 0, queued: 0, running: 0, partial: 0, failed: 0, cancelled: 0, low: 0, medium: 0, high: 0, critical: 0 }), { status: 200 })
      }
      if (path.startsWith('/api/v1/dashboard/trends')) return new Response('[]', { status: 200 })
      if (path.startsWith('/api/v1/analyses') || path.startsWith('/api/v1/repositories')) {
        return new Response(JSON.stringify({ items: [], nextCursor: null }), { status: 200 })
      }
      return new Response('{}', { status: 404 })
    }))

    render(<App />)
    await user.click(await screen.findByRole('link', { name: /open workspace/i }))
    expect(await screen.findByRole('heading', { name: 'Change intelligence' })).toBeInTheDocument()
  })

})
