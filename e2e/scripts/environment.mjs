// Settings shared by the preparation script and the Playwright configuration.
// Nothing here has a default for a secret: both values must come from the environment.

const connectionString = process.env.E2E_CONNECTION_STRING
const password = process.env.E2E_PASSWORD

if (!connectionString || !password) {
  throw new Error(
    'Set E2E_CONNECTION_STRING (a connection string to a database whose name ends with _e2e) ' +
      'and E2E_PASSWORD (a password of 10 to 128 characters for the fictitious accounts). See e2e/README.md.',
  )
}

// The journey writes real rows, so it refuses to run against anything that is not meant for it.
const database = /(?:^|;)\s*Database\s*=\s*([^;]+)/i.exec(connectionString)?.[1].trim()
if (!database?.endsWith('_e2e')) {
  throw new Error('E2E_CONNECTION_STRING must point to a database whose name ends with _e2e.')
}

export { connectionString, password }
