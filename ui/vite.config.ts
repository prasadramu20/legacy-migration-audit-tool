import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// For development, run `legacyaudit ui` as well: the API is passed through to it.
export default defineConfig({
  plugins: [react()],
  server: { proxy: { '/api': { target: 'http://127.0.0.1:5180', changeOrigin: true } } },
})
