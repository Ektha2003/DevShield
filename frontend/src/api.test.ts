import { afterEach, describe, expect, it, vi } from 'vitest'
import { api } from './api'

afterEach(() => vi.unstubAllGlobals())

describe('API client', () => {
  it('sends same-origin credentials and the CSRF marker on writes', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetchMock)
    await api.logout()
    expect(fetchMock).toHaveBeenCalledWith('/api/v1/auth/logout', expect.objectContaining({ credentials: 'include' }))
    const request = fetchMock.mock.calls[0][1] as RequestInit
    expect(new Headers(request.headers).get('X-DevShield-CSRF')).toBe('1')
  })

  it('rotates the HttpOnly-cookie session once after an unauthorized response', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response('{}', { status: 401 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ id: 'u', login: 'dev', workspaces: [] }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)
    await expect(api.me()).resolves.toMatchObject({ login: 'dev' })
    expect(fetchMock).toHaveBeenCalledTimes(3)
    expect(fetchMock.mock.calls[1][0]).toBe('/api/v1/auth/refresh')
  })

  it('surfaces backend ProblemDetails without leaking response internals', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ detail: 'Not authorized' }), { status: 403 })))
    await expect(api.summary('workspace')).rejects.toMatchObject({ status: 403, message: 'Not authorized' })
  })

  it('normalises network failure for page-level error states', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('socket details')))
    await expect(api.me()).rejects.toMatchObject({ status: 0, message: 'DevShield API is unreachable. Check your connection and retry.' })
  })

  it('preserves the scan inventory wrapper returned by the backend', async () => {
    const inventory = { scanId: null, page: { items: [], nextCursor: null } }
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify(inventory), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)
    await expect(api.files('workspace', 'repo')).resolves.toEqual(inventory)
    expect(fetchMock.mock.calls[0][0]).toBe('/api/v1/repositories/repo/files?workspaceId=workspace')
  })
})
