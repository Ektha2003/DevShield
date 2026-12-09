import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv } from 'vite'

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'DEV_')
  const target = env.DEV_API_PROXY_TARGET || 'http://localhost:5071'

  return {
    plugins: [react()],
    server: {
      proxy: { '/api': target, '/health': target, '/hubs': { target, ws: true } },
    },
  }
})
