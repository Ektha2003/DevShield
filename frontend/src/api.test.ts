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

it('uses one refresh for concurrent expired requests', async () => {
  let calls = 0
  let rotations = 0
  vi.stubGlobal('fetch', vi.fn(async (path: string) => {
    if (path.endsWith('/refresh')) {
      rotations++
      return new Response(null, {status: 204})
    }
    return new Response('{}', {status: ++calls <= 5 ? 401 : 200})
  }))
  await Promise.all([api.me(), api.summary('w'), api.trends('w'), api.me(), api.summary('w')])
  expect(rotations).toBe(1)
  expect(calls).toBe(10)
})

it('follows repository cursors and numeric pull request boundaries', async () => {
  const fetchMock = vi.fn()
    .mockResolvedValueOnce(Response.json({items:[{id:'r'}],nextCursor:'after'}))
    .mockResolvedValueOnce(Response.json({items:[{id:'s'}],nextCursor:null}))
    .mockResolvedValueOnce(Response.json(Array.from({length:100},(_,i)=>({number:101-i}))))
    .mockResolvedValueOnce(Response.json([{number:1}]))
  vi.stubGlobal('fetch', fetchMock)
  expect((await api.repositories('w')).items).toHaveLength(2)
  expect(fetchMock.mock.calls[1][0]).toContain('&cursor=after')
  expect(await api.pulls('w','r')).toHaveLength(101)
  expect(fetchMock.mock.calls[3][0]).toContain('&before=2')
})

it('rejects a repeated cursor instead of requesting the same page again', async () => {
  const fetchMock = vi.fn(async () => Response.json({items:[], nextCursor:'stuck'}))
  vi.stubGlobal('fetch', fetchMock)
  await expect(api.repositories('w')).rejects.toMatchObject({status:502})
  expect(fetchMock).toHaveBeenCalledTimes(2)
})
