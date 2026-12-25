import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: 'e2e',
  outputDir: '../.local/e2e',
  timeout: 30_000,
  fullyParallel: true,
  reporter: 'list',
  use: { baseURL: process.env.E2E_URL ?? 'http://127.0.0.1:5081', channel: process.env.E2E_CHANNEL ?? 'msedge', locale: 'tr-TR', colorScheme: process.env.E2E_SCHEME === 'dark' ? 'dark' : 'light', screenshot: 'only-on-failure' },
  projects: [
    { name: 'masaustu', use: { viewport: { width: 1360, height: 850 } } },
    { name: 'telefon', use: { ...devices['Pixel 7'], channel: process.env.E2E_CHANNEL ?? 'msedge' } },
  ],
})
