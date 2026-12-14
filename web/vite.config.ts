import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    // Same origin for the browser: no CORS configuration is needed.
    proxy: { '/api': 'http://localhost:5080' },
  },
  test: { environment: 'jsdom' },
})
