# End-to-end tests

Two Playwright journeys against the real API and a real PostgreSQL database.

**Support** (`support-journey.spec.ts`):

1. A requester registers, signs in and opens a ticket.
2. A support agent takes it, starts work, asks for information and waits for the requester.
3. The requester answers, which resumes the work.
4. The agent resolves it.
5. The requester sees the resolution and signs out; a private page then sends them back to sign in.

**AI** (`ai-journey.spec.ts`), with the real AI service and ingestion worker, and **simulated models**:

1. An administrator adds an article, and its page shows when the worker has indexed it.
2. A requester opens two tickets about the same thing. The API embeds them.
3. A support agent asks the knowledge base a question, and reads the source of the answer.
4. The ticket's page shows the similar one. The Copilot analyzes the ticket with it, and cites the same source.
5. The AI agent proposes a classification and an internal note. Nothing changes until the support agent
   approves them.
6. The ticket and its timeline show the changes, and that the AI proposed them. The requester sees the new
   priority, and nothing about the AI.
7. The runs page shows the run and the numbers, and says that they include simulated runs.
8. The support agent creates an access token. A real MCP client reads the ticket with it, through the real MCP
   server, without anybody's name or internal notes, and can read nothing more once the token is revoked.
9. The support agent resolves the ticket and prepares an article from it. The names, the email and the password are
   replaced, a text with an email is refused, and the corrected one is published for support staff only.
10. The administrator deletes the first article, and the test deletes the second.

The script of the simulated chat model is in `ai-service/tests/e2e_server.py`, and each of its texts says
"Simulated". The journey checks that the parts work together. It says nothing about how good a model is.

Every wait is for something the user can see (a heading, a timeline line, a comment); there are no
fixed sleeps.

## Isolation

- It uses its own database, `ticketflow_e2e`, created by `scripts/setup-e2e-database.sql`. Both the
  preparation script and the Playwright configuration refuse any connection string whose database name
  does not end with `_e2e`.
- `scripts/setup-ai.sql`, run after it, creates the `vector` extension there, which the migrations need,
  and the AI service's E2E role, `ticketflow_ai_e2e`. The AI service and
  its worker connect as that role. The worker also indexes any other document that is waiting in this
  database.
- Servers are started by the test run on ports 5080, 5173 and 8091 (the AI service), and an existing server is never reused,
  because it could be using another database. Stop your development servers first.
- The requesters are new in every run (`e2e-<random>@example.com`). The agent and the administrator are
  among the demo accounts, created by `demo seed`, which `npm test` runs first together with `database
  migrate`. Both are idempotent.
- Nothing is hard-coded: the database connections and the password of the fictitious accounts come from
  `E2E_CONNECTION_STRING`, `E2E_AI_DATABASE_URL` and `E2E_PASSWORD`. The key between the API and the AI
  service is new in every run. If you change `E2E_PASSWORD` for a database that already has
  the demo accounts, they keep the old one: use the same value every time or recreate the database.

## Running

See the [README](../README.md#end-to-end-journey). `npm test` prepares the database and runs the
journeys; `npm run test:only` skips the preparation; `npm run screenshots` regenerates `docs/screenshots`.

## When a journey fails or is slow

`server-logs/` (ignored by Git) has what the servers of the last run wrote: `api.log`, with the time of each
request and each SQL command, and `ai-service.log`. The values of SQL parameters are not in it. CI uploads both
when a journey fails, after `npm run check-logs` finds no secret of the run in them.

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
