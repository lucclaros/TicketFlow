import { mkdirSync } from 'node:fs'
import { defineConfig } from '@playwright/test'
import { aiDatabaseUrl, aiServiceKey, connectionString } from './scripts/environment.mjs'

const api = 'http://localhost:5080'
const web = 'http://localhost:5173'
const ai = 'http://127.0.0.1:8091'

// What the servers of the last run wrote, with times, to explain a journey that failed or was slow.
const logs = 'server-logs'
mkdirSync(logs, { recursive: true })

// The time of each request and of each SQL command, without the values of its parameters.
const apiLogging = [
  '--Logging:Console:FormatterName=simple',
  '--Logging:Console:FormatterOptions:SingleLine=true',
  '"--Logging:Console:FormatterOptions:TimestampFormat=HH:mm:ss.fff "',
  '--Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics=Information',
  '--Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command=Information',
].join(' ')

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
      command: `dotnet run --project ../src/TicketFlow.Api --no-launch-profile -- ${apiLogging} > ${logs}/api.log 2>&1`,
      url: `${api}/api/health`,
      // Never attach to a server that may be using another database.
      reuseExistingServer: false,
      timeout: 120_000,
      env: {
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: api,
        ConnectionStrings__TicketFlow: connectionString,
        RateLimiting__AuthenticationPermitsPerMinute: '100',
        AiService__BaseUrl: ai,
        AiService__ServiceKey: aiServiceKey,
        // It stores what it would send, and never calls GitHub.
        GitHub__Mode: 'Demo',
        GitHub__Repository: 'example/ticketflow-e2e',
        // The same for the news of an escalation.
        Notifications__Mode: 'Demo',
        Notifications__Channel: 'Slack',
      },
    },
    {
      // The real AI service and ingestion worker, with simulated models: no Ollama, and nothing paid.
      command: `uv run --locked python -m tests.e2e_server > ../e2e/${logs}/ai-service.log 2>&1`,
      cwd: '../ai-service',
      url: `${ai}/health`,
      reuseExistingServer: false,
      timeout: 120_000,
      env: { E2E_AI_DATABASE_URL: aiDatabaseUrl, E2E_AI_SERVICE_KEY: aiServiceKey },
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
