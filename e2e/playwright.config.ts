import { defineConfig } from '@playwright/test'
import { connectionString } from './scripts/environment.mjs'

const api = 'http://localhost:5080'
const web = 'http://localhost:5173'

export default defineConfig({
  testDir: 'tests',
  outputDir: 'test-results',
  // One browser at a time, and no retries: a failure that a retry hides is the one worth seeing.
  workers: 1,
  retries: 0,
  timeout: 90_000,
  expect: { timeout: 10_000 },
  reporter: [['list']],
  use: {
    baseURL: web,
    // Kept only for failures. Traces include request bodies, so they stay out of the repository.
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    // Locally the installed Chrome is enough; CI installs Chromium and leaves this unset.
    channel: process.env.E2E_BROWSER_CHANNEL || undefined,
  },
  webServer: [
    {
      command: 'dotnet run --project ../src/TicketFlow.Api --no-launch-profile',
      url: `${api}/api/health`,
      // Never attach to a server that may be using another database.
      reuseExistingServer: false,
      timeout: 120_000,
      env: {
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: api,
        ConnectionStrings__TicketFlow: connectionString,
        RateLimiting__AuthenticationPermitsPerMinute: '100',
      },
    },
    {
      command: 'npm run dev -- --strictPort',
      cwd: '../web',
      url: web,
      reuseExistingServer: false,
      timeout: 60_000,
    },
  ],
})
