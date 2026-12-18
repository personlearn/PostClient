import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// 前端构建产物直接输出到后端 wwwroot，由 ASP.NET Core 单进程托管
export default defineConfig(({ command }) => ({
  base: command === 'build' ? './' : '/',
  plugins: [vue()],
  build: {
    outDir: '../src/PostClient.Api/wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 3000,
  },
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://localhost:5080',
      '/mcp': 'http://localhost:5080',
    },
  },
}))