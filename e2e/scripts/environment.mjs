// Settings shared by the preparation script and the Playwright configuration.
// Nothing here has a default for a secret: the three values must come from the environment.

import { randomBytes } from 'node:crypto'

const connectionString = process.env.E2E_CONNECTION_STRING
const password = process.env.E2E_PASSWORD
const aiDatabaseUrl = process.env.E2E_AI_DATABASE_URL

if (!connectionString || !password || !aiDatabaseUrl) {
  throw new Error(
    'Set E2E_CONNECTION_STRING (a connection string to a database whose name ends with _e2e), ' +
      'E2E_AI_DATABASE_URL (the postgresql:// URL of the same database for the AI role) ' +
      'and E2E_PASSWORD (a password of 10 to 128 characters for the fictitious accounts). See e2e/README.md.',
  )
}

// The journey writes real rows, so it refuses to run against anything that is not meant for it.
const database = /(?:^|;)\s*Database\s*=\s*([^;]+)/i.exec(connectionString)?.[1].trim()
if (!database?.endsWith('_e2e')) {
  throw new Error('E2E_CONNECTION_STRING must point to a database whose name ends with _e2e.')
}

if (new URL(aiDatabaseUrl).pathname !== `/${database}`) {
  throw new Error('E2E_AI_DATABASE_URL must point to the same database as E2E_CONNECTION_STRING.')
}

// Between the API and the AI service of this run only. Playwright's workers inherit it.
const aiServiceKey = (process.env.E2E_AI_SERVICE_KEY ??= randomBytes(32).toString('hex'))

export { aiDatabaseUrl, aiServiceKey, connectionString, password }
