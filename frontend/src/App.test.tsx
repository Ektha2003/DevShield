import { afterEach, describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import App from './App'

afterEach(() => vi.unstubAllGlobals())

describe('public landing page', () => {
  it('shows product engines, privacy information and GitHub sign-in', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 401 })))
    render(<App/>)
    expect(await screen.findByRole('heading', { name: /ship changes/i })).toBeInTheDocument()
    expect(screen.getByText('IntentLock')).toBeInTheDocument()
    expect(screen.getByText('CodeRipple')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /sign in with github/i })).toHaveAttribute('href', '/api/v1/auth/github')
  })
})
