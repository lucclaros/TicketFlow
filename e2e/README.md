# End-to-end tests

One Playwright journey against the real API and a real PostgreSQL database:

1. A requester registers, signs in and opens a ticket.
2. A support agent takes it, starts work, asks for information and waits for the requester.
3. The requester answers, which resumes the work.
4. The agent resolves it.
5. The requester sees the resolution and signs out; a private page then sends them back to sign in.

Every wait is for something the user can see (a heading, a timeline line, a comment); there are no
fixed sleeps.

## Isolation

- It uses its own database, `ticketflow_e2e`, created by `scripts/setup-e2e-database.sql`. Both the
  preparation script and the Playwright configuration refuse any connection string whose database name
  does not end with `_e2e`.
- `scripts/setup-ai.sql`, run after it, creates the `vector` extension there, which the migrations need,
  and the AI service's E2E role, `ticketflow_ai_e2e`. Nothing in the journey connects as that role yet.
- Servers are started by the test run on ports 5080 and 5173, and an existing server is never reused,
  because it could be using another database. Stop your development servers first.
- The requester is new in every run (`e2e-<random>@example.com`). The agent is one of the demo accounts,
  created by `demo seed`, which `npm test` runs first together with `database migrate`. Both are
  idempotent.
- Nothing is hard-coded: the database connection and the password of the fictitious accounts come from
  `E2E_CONNECTION_STRING` and `E2E_PASSWORD`. If you change `E2E_PASSWORD` for a database that already has
  the demo accounts, they keep the old one: use the same value every time or recreate the database.

## Running

See the [README](../README.md#end-to-end-journey). `npm test` prepares the database and runs the
journey; `npm run test:only` skips the preparation; `npm run screenshots` regenerates `docs/screenshots`.

## When a sign-in fails

Retries are off on purpose, so an intermittent failure is not hidden. A failing run leaves, in
`test-results/` (ignored by Git):

- `trace.zip`: open it with `npx playwright show-trace <file>`.
- A screenshot of each browser context and `error-context.md`.
- `authentication-requester.txt` and `authentication-agent.txt`, attached to the test result: the
  ordered list of requests to `/api/auth/*` with method, path and HTTP status, or the network error.
  The log never reads bodies or headers, so it has no credentials. Example of a rejected sign-in:

```text
+  4479ms agent -> POST /api/auth/login
+  4590ms agent <- POST /api/auth/login 401
```

Playwright traces do record request bodies, so a trace of a sign-in contains the password of the
fictitious account. That is why they are never committed and why the password belongs to a database that
exists only for these tests. In CI the traces are uploaded only when the run fails, and are kept for 7 days.
