import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { existsSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { defineConfig } from 'vitest/config'
import { loadEnv } from 'vite'

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'DEV_')
  const target = env.DEV_API_PROXY_TARGET || 'https://localhost:7235'
  const certificateDirectory = join(process.env.LOCALAPPDATA || '', 'DevShield', 'https')
  const certificatePath = env.DEV_HTTPS_CERT_PATH || join(certificateDirectory, 'localhost.pem')
  const privateKeyPath = env.DEV_HTTPS_KEY_PATH || join(certificateDirectory, 'localhost.key')
  const hasHttpsCertificate = existsSync(certificatePath) && existsSync(privateKeyPath)
  const https = env.DEV_HTTPS_DISABLE === 'true' ? undefined : hasHttpsCertificate
    ? { cert: readFileSync(certificatePath), key: readFileSync(privateKeyPath) }
    : undefined
  if (mode === 'development' && env.DEV_HTTPS_DISABLE !== 'true' && !https) {
    throw new Error('Trusted localhost HTTPS files are missing. Run frontend/scripts/setup-local-https.ps1 first.')
  }

  return {
    plugins: [react(), tailwindcss()],
    server: {
      host: 'localhost',
      port: 5173,
      strictPort: true,
      https,
      proxy: {
        '/api': {
          target,
          changeOrigin: true,
          // Browser navigations to OAuth routes must reach the API through the configured tunnel.
          headers: new URL(target).protocol === 'https:' && new URL(target).hostname.endsWith('.devtunnels.ms')
            ? { 'X-Tunnel-Skip-AntiPhishing-Page': 'true' }
            : undefined,
        },
        '/health': { target, changeOrigin: true },
        '/hubs': { target, changeOrigin: true, ws: true },
      },
    },
    build: {
      rolldownOptions: {
        output: {
          manualChunks(id) {
            if (id.includes('node_modules/@xyflow/react')) return 'dependency-graph'
            if (id.includes('node_modules/recharts')) return 'analysis-charts'
            if (id.includes('node_modules/lucide-react')) return 'icons'
            if (id.includes('node_modules/@tanstack/react-query')) return 'server-state'
            if (id.includes('node_modules/react-dom') || id.includes('node_modules/react/')) return 'react-core'
          },
        },
      },
    },
    test: { environment: 'jsdom', setupFiles: './src/test/setup.ts', css: true, include: ['src/**/*.test.{ts,tsx}'] },
  }
})
