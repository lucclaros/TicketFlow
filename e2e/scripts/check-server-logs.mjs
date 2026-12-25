// Fails when what the servers of the last run wrote has a secret. CI uploads those files when a journey
// fails, and anybody can download the artifacts of a public repository (R-021-2).

import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { aiDatabaseUrl, aiServiceKey, connectionString, password } from './environment.mjs'

const folder = 'server-logs'

const secrets = {
  "the fictitious accounts' password": password,
  "the database's password": /(?:^|;)\s*Password\s*=\s*([^;]+)/i.exec(connectionString)?.[1],
  "the AI role's password": decodeURIComponent(new URL(aiDatabaseUrl).password),
  // A key of this process, unless the environment gives the one that the run used.
  'the service key': aiServiceKey,
}
const shapes = {
  'an access token': /\btf[dp]_[\w-]{10,}/,
  'an authorization header': /\bBearer\s+[\w.-]{10,}/i,
  'a cookie': /\bset-cookie\b|\.AspNetCore\.[\w.]+=|XSRF-TOKEN=/i,
  'a password in a connection string': /\bPassword\s*=\s*[^\s;'"?]/i,
  'the value of an SQL parameter': /@\w+='(?!\?')/,
}

const files = readdirSync(folder)
if (files.length === 0) throw new Error(`There is nothing to check in ${folder}.`)

let found = 0
for (const file of files) {
  const text = readFileSync(join(folder, file), 'utf8')
  // What was found, never its value.
  const names = [
    ...Object.entries(secrets).filter(([, value]) => value && text.includes(value)),
    ...Object.entries(shapes).filter(([, shape]) => shape.test(text)),
  ].map(([name]) => name)
  for (const name of names) console.error(`${file} has ${name}.`)
  found += names.length
  if (names.length === 0) console.log(`${file}: no secret, ${text.split('\n').length} lines.`)
}
process.exit(found === 0 ? 0 : 1)
