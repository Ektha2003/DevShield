import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { defineConfig } from 'vitest/config'
import { loadEnv } from 'vite'

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'DEV_')
  const target = env.DEV_API_PROXY_TARGET || 'https://0jc0rq3g-7235.inc1.devtunnels.ms'

  return {
    plugins: [react(), tailwindcss()],
    server: {
      proxy: { '/api': target, '/health': target, '/hubs': { target, ws: true } },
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
