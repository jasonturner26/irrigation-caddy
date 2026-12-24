import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

const api = 'http://localhost:5080'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  build: { outDir: '../IrrigationCaddy.Api/wwwroot', emptyOutDir: true },
  server: { proxy: { '/api': api, '/live': { target: api, ws: true } } },
})
