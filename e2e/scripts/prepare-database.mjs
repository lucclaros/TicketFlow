// Applies the migrations and creates the fictitious accounts the journey signs in with.
// Both commands are idempotent, so this can run before every test run.
import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { connectionString, password } from './environment.mjs'

const project = fileURLToPath(new URL('../../src/TicketFlow.Api', import.meta.url))
const env = {
  ...process.env,
  ConnectionStrings__TicketFlow: connectionString,
  TICKETFLOW_DEMO_PASSWORD: password,
}

for (const command of [['database', 'migrate'], ['demo', 'seed']]) {
  const result = spawnSync('dotnet', ['run', '--project', project, '--no-launch-profile', '--', ...command], {
    env,
    stdio: ['ignore', 'inherit', 'inherit'],
  })
  if (result.status !== 0) {
    console.error(`"${command.join(' ')}" failed.`)
    process.exit(result.status ?? 1)
  }
}
