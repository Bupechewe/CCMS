import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { loadEnv, type Plugin } from 'vite'
import { defineConfig } from 'vitest/config'

/**
 * Adds a Content-Security-Policy to the built page only; the development server needs inline scripts.
 * A meta tag cannot forbid framing, so the web host must also send the headers in docs/HOSTING-SETTINGS.md.
 */
function contentSecurityPolicy(): Plugin {
  let apiOrigin = ''
  return {
    name: 'ccms-content-security-policy',
    apply: 'build',
    configResolved(config) {
      const base = loadEnv(config.mode, config.envDir || config.root, 'VITE_').VITE_API_BASE_URL?.trim()
      // The live connection upgrades to a WebSocket on the same host.
      if (base?.startsWith('http')) {
        const { origin } = new URL(base)
        apiOrigin = ` ${origin} ${origin.replace(/^http/, 'ws')}`
      }
    },
    transformIndexHtml: () => [{
      tag: 'meta',
      injectTo: 'head-prepend',
      attrs: {
        'http-equiv': 'Content-Security-Policy',
        content: [
          "default-src 'self'",
          "script-src 'self'",
          "style-src 'self' 'unsafe-inline'",
          "img-src 'self' data: blob:",
          "font-src 'self' data:",
          `connect-src 'self'${apiOrigin}`,
          "object-src 'none'",
          "base-uri 'self'",
          "form-action 'self'",
        ].join('; '),
      },
    }],
  }
}

export default defineConfig({
  plugins: [react(), tailwindcss(), contentSecurityPolicy()],
  test: {
    environment: 'jsdom',
    setupFiles: './src/test/setup.ts',
    include: ['src/**/*.{test,spec}.{ts,tsx}'],
  },
  server: {
    proxy: {
      '/api': {
        target: 'http://localhost:5147',
        changeOrigin: true,
        ws: true,
      },
    },
  },
})
