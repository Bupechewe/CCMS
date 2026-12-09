import { defineConfig, devices } from '@playwright/test'

// The journeys against the real API and a throwaway SQL Server database (npm run test:real).
// Kept apart from playwright.config.ts, whose tests use a mocked API and need no database.
export default defineConfig({
  testDir: './e2e-real',
  globalSetup: './e2e-real/global-setup.ts',
  // One database and one first administrator are shared, so the tests run one after another.
  workers: 1,
  fullyParallel: false,
  retries: 0,
  timeout: 90_000,
  reporter: 'list',
  use: { trace: 'off', timezoneId: 'Africa/Lusaka' },
  projects: [{ name: 'real-stack', use: { ...devices['Desktop Chrome'] } }],
})
