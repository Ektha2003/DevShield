// @vitest-environment node
import { afterEach, expect, it, vi } from 'vitest'
import { resolveConfig, type ProxyOptions } from 'vite'

afterEach(() => vi.unstubAllEnvs())

it.each([
  ['https://example-7235.inc1.devtunnels.ms', true],
  ['https://localhost:7235', false],
])('configures the API and SignalR upstream for %s', async (target, tunnel) => {
  vi.stubEnv('DEV_API_PROXY_TARGET', target)
  const config = await resolveConfig({ mode: 'test' }, 'serve')
  const api = config.server.proxy?.['/api'] as ProxyOptions
  expect(api).toMatchObject({ target, changeOrigin: true })
  expect(api.headers?.['X-Tunnel-Skip-AntiPhishing-Page']).toBe(tunnel ? 'true' : undefined)
  expect(config.server.proxy?.['/hubs']).toMatchObject({ target, changeOrigin: true, ws: true })
})
