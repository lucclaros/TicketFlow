# Project status — TicketFlow AI

The single place to pick the work up from. It is kept current after every block of work, so another
session can continue without the conversation history. Coordination between the developer and the
supervisor sessions lives in `docs/coordination/` (see `AGENT_COORDINATION.md`).

Updated: 2026-12-25, by the developer.

## Current state

- **Product:** the TicketFlow MVP is complete and published, at `88ca4a2` on `main`. It covers accounts
  and roles, tickets, assignment, the status workflow, the conversation and timeline, the queue with
  search and filters, the dashboard, demo data, Docker and CI. TicketFlow AI adds AI features on top of
  it, on the branch `feature/ticketflow-ai`.
- **Phase:** phase 0 is approved (review R-001), and so are T-003, T-005 and T-006 (R-002). Milestone M1
  is under way:
  - T-010, the AI service skeleton, and T-007, the docs after the move to the laptop, are approved (R-003)
    and on GitHub. CI run 51057246605 passed, with the new `ai-service` job.
  - T-012, the access tokens, is approved (R-004) and on GitHub. CI run 51062965078 passed.
  - T-011, the model layer and the smoke command, is approved (R-005) and on GitHub. CI run 51072851243
    passed. Its real run was on 2026-12-25, and `qwen3:1.7b` is the chat model (P1.2).
  - T-014, pgvector, the `ai` schema and the AI service's role, is approved (R-006) and on GitHub. CI run
    51087773278 passed, with the pgvector image and the AI setup steps.
  - T-013, the AI runs, is approved (R-007): the API's run endpoints and dispatcher, and the AI
    service's first run kind, `analyze`, which summarizes a ticket and its conversation. The approval had
    one condition, R-007-1: the run tests depended on their order. The fix is checked, and T-013 is on
    GitHub. CI run 51136901592 passed.
  - T-015, the ingestion worker, is approved (R-008) and on GitHub. CI run 51147662257 passed. The `ticketflow-ai-worker` command
    turns knowledge-base documents into chunks with embeddings, with the review additions (R-001-6,
    R-005-4, R-006-1 to R-006-3, R-007-2) in the migration `AddIngestionRules` and `setup-ai.sql`. It has
    run with `nomic-embed-text` since 2026-12-25.
  - T-016, the knowledge-base API, is approved (R-009) and on GitHub: upload, list, detail, delete and
    reindex, 9 synthetic documents in `demo seed`, the fixes for R-008-1 to R-008-3, and the event loop
    for asyncpg on Windows (D-018 rule 6).
  - T-017, retrieval, is approved (R-011) and on GitHub: `POST /v1/retrieval/search` in the AI service and
    `GET /api/kb/search` in the API, with the fixes for R-009-1 and R-009-2. CI run 51816022780 passed.
  - T-018, answers with sources, is approved (R-012) and on GitHub. CI run 51819061449 passed. It adds the `Answer` run, `POST /api/kb/answers`, the "Ask the
    knowledge base" page and the migration `AddAnswerRuns`. `ticketflow_test` and `ticketflow_e2e` have the
    migration; `ticketflow` does not yet.
  - R-012's two fixes are approved and on GitHub (`8d1b9d7`). CI run 51821619800 passed.
  - T-019, the full ticket analysis (R-013), and T-020, the Copilot panel (R-014), are approved and on GitHub
    (`b983dc7`), and so are the fixes of R-013's four findings (`6fe83f7`).
  - T-021, internal notes, is approved (R-015) and on GitHub (`b42010e`).
  - T-022, action proposals, is approved (R-016) and on GitHub (`1726b27`).
  - T-023, the agent, is approved (R-017) and on GitHub (`f945c6d`).
  - T-024, the agent's UI, is approved (R-018) and on GitHub (`5a558c5`), with the fixes of R-016-1, R-017-1 and
    R-017-2.
  - T-025, the AI metrics, is approved (R-019) and on GitHub (`2c670f0`).
  - T-026, the M1 check, is approved (R-020) and on GitHub (`fd98adb`): the whole flow in a browser, with
    simulated models in every CI run, and once with the real ones. Its CI passed, so **M1 is closed**.
  - T-027, the knowledge-base pages, is approved (R-021) and on GitHub (`293baf5`).
  - T-028, similar tickets, is approved (R-022) and on GitHub (`529826c`), with the fixes of R-021. Its CI passed.
  - T-029, publishing a resolved ticket, is approved (R-023) and on GitHub (`65597f3`). Its CI passed. The fixes
    of R-023's two findings are in `ef73569`.
  - T-030, the paid providers' adapters, is approved (R-024) and on GitHub (`2955284`). Its CI passed. It was tested with
    mocks only: no request was sent to a provider. The fixes of R-024's three findings are in `5ac8ae7`.
  - T-031, access tokens and the MCP server, is approved (R-025) and on GitHub (`650e66f`). CI run 51859039397 passed.
  - T-032, GitHub issues, is approved (R-026) and on GitHub (`8858061`). CI run 51865127215 passed. It was tested with a
    fake GitHub only. The fix of R-026-1 goes with T-033.
  - T-033, notifications of escalations, is approved (R-027) and on GitHub (`5a6989b`). CI run 51870858815 passed. It was
    tested with fake channels only. The fix of R-027-1 goes with T-034.
  - T-034, the evaluation suite, is approved (R-028) and on GitHub (`a005562`). CI run 51878543475 passed. It has reports of
    real runs with Ollama.
  - T-035, the security tests, is done and waits for its review.
  - The migrations `AddGitHubIssues` (T-032) and `AddEscalationNotifications` (T-033) are on `ticketflow_test` and
    `ticketflow_e2e`, not on `ticketflow`.
  - The migration `AddLlmCallError` (T-030) is on `ticketflow_test` and `ticketflow_e2e`, not on `ticketflow`.
  - The migrations `AddTicketEmbeddingJobs` (T-028) and `AddKbDocumentSourceTicket` (T-029) are on `ticketflow_test` and `ticketflow_e2e`, not on `ticketflow`.
  - The migrations `AddInternalNotes` (T-021), `AddActionProposals` (T-022), `AddTriageRuns` (T-023) and
    `AddInternalNoteRun` (T-024) are on `ticketflow_test` and `ticketflow_e2e`; `ticketflow` does not have them yet.
- **Environment:** the user's desktop PC, again since 2026-12-25 (D-018). From T-007 to T-015, the work ran
  on a laptop (D-014).
  - **PostgreSQL:** 18.7 portable in `D:\Tools\PostgreSQL18`, with pgvector 1.0.0 installed by T-002,
    built with MinGW-w64 (D-009). `ticketflow`, `ticketflow_test` and `ticketflow_e2e` are at
    `AddIngestionRules`. On the laptop's databases, on 2026-12-22, T-014 ran `scripts/setup-ai.sql` on it and migrated
    `ticketflow`, `ticketflow_test` and `ticketflow_e2e`: each has the `vector` extension and the `ai`
    schema, and the three AI login roles exist. In `ticketflow`, the 11 data tables kept their row counts,
    and `__EFMigrationsHistory` gained the two migrations. T-013 applied `AddAiRuns` to the three
    databases. It deleted the delegated tokens that had no run: 114 in `ticketflow_test`, all test
    leftovers, and none in `ticketflow` or `ticketflow_e2e`. In `ticketflow`, the 12 data tables kept their
    row counts, and `__EFMigrationsHistory` gained the migration. T-015 ran `setup-ai.sql` again, which
    revoked `TEMPORARY` from `PUBLIC` on the three databases, and its tests applied `AddIngestionRules`
    to `ticketflow_test`. The desktop PC's databases got
    `setup-ai.sql` and the migrations on 2026-12-25, after a backup.
  - **AI runtimes:** Python 3.12.0 and uv 0.14.0. Ollama 0.40.25 is in `D:\Tools\Ollama`. Only the local
    helper `D:\Tools\ticketflow\run-ollama.ps1` starts it, under D-015 and D-018. It has `qwen3:1.7b` and
    `nomic-embed-text`.
  - **Docker:** not installed, so Compose is verified in CI.
  - **Resources (D-018):** tools, caches and temporary work go under `D:\Tools`, and nothing new on C:.
    D-012 has the thresholds. Heavy jobs run one at a time. Ollama runs its models on the GPU, a Radeon
    RX 6700 XT with 12 GB, through Vulkan.

## Completed phases

| Phase | Result | Where |
|---|---|---|
| MVP stages 0–8 | Approved by the previous reviewer; CI passed all four jobs on `88ca4a2` | `README.md`, `docs/api.md` |
| Phase 0 — audit and plan | Approved in R-001 (T-001), with T-004 | `ARCHITECTURE.md`, this file |

## Implementation plan

The order puts the [end-to-end flow](ARCHITECTURE.md#the-end-to-end-flow) first: a thin slice that makes
the whole flow work, milestone **M1**, and then the breadth. The flow is: a ticket is created, the AI
analyzes it with sources retrieved from the knowledge base, the agent queries TicketFlow through its tools
and proposes an action, a person approves it, the backend executes it, and the result, the audit trail and
the metrics are recorded and visible. Phase numbers are those of the project brief; the **Order** column
is the order of work. Every task:

- updates the documentation it affects;
- runs the checks for the change;
- says which results came from fakes and which from real runs;
- follows the resource rules (D-014).

Each task shows its queue ID (T-###) next to its plan ID (P#.#). The queue, with each task's status and
dependencies, is `docs/coordination/TASK_QUEUE.md`. Criteria marked with an R-001 finding come from that
review (`docs/coordination/REVIEW_QUEUE.md`).

### Before phase 1

- **T-003:** CI runs on pushes to `feature/ticketflow-ai`. Approved in R-002, `b90744a`; the first CI run
  of the work branch passed.
- **T-004:** README note on crash recovery. Approved in R-001, `2927403`.
- **T-005:** R-001's findings folded into this file and `ARCHITECTURE.md`. Approved in R-002, `5554707`.
- **T-006:** the MIT license (D-011). Approved in R-002, `8a3c87c`.

### Milestone M1 — the end-to-end flow

| Order | ID | Task | Phase |
|---|---|---|---|
| 1 | T-010 | P1.1 AI service skeleton | 1 |
| 2 | T-011 | P1.2 LLM and embedding layer, Ollama in `D:\Tools\Ollama` | 1 |
| 3 | T-012 | P1.3 Access tokens (delegated and personal) | 1 |
| 4 | T-013 | P1.4 AI runs: API, dispatcher, run history | 1 |
| 5 | T-014 | P2.1 pgvector, the `ai` schema and the least-privilege role | 2 |
| 6 | T-015 | P2.2 Ingestion worker | 2 |
| 7 | T-016 | P2.3 Knowledge-base API and synthetic demo documents | 2 |
| 8 | T-017 | P3.1 Retrieval | 3 |
| 9 | T-018 | P3.2 Grounded answers with citations | 3 |
| 10 | T-019 | P4.1 Ticket analysis pipeline | 4 |
| 11 | T-020 | P4.2 Copilot panel | 4 |
| 12 | T-021 | P4.3 Internal notes | 4 |
| 13 | T-022 | P5.1 Action proposals with approval | 5 |
| 14 | T-023 | P5.2 Agent loop with tools | 5 |
| 15 | T-024 | P5.3 Agent UI: trace, proposals, run history | 5 |
| 16 | T-025 | P5.4 AI metrics panel | 5 |
| 17 | T-026 | M1 check: a Playwright run of the whole flow, plus a recorded real run | — |

### After M1

| Order | ID | Task | Phase |
|---|---|---|---|
| 18 | T-027 | P2.4 Knowledge-base management UI | 2 |
| 19 | T-028 | P2.5 Ticket embeddings and similar tickets | 2 |
| 20 | T-029 | P4.4 Publish a resolved ticket to the knowledge base | 4 |
| 21 | T-030 | P1.5 Paid provider adapters (mock-tested) | 1 |
| 22 | T-031 | P6.1 Personal access tokens UI and MCP server | 6 |
| 23 | T-032 | P6.2 GitHub Issues integration | 6 |
| 24 | T-033 | P6.3 Outbound notifications | 6 |
| 25 | T-034 | P7.1 Evaluation suite and reports | 7 |
| 26 | T-035 | P7.2 Security test suite | 7 |
| 27 | T-036 | P7.3 Retrieval experiments: ANN index, hybrid search, reranking | 7 |
| 28 | T-037 | P7.4 Observability | 7 |
| 29 | T-038 | P8.1 Docker and Compose for the AI stack | 8 |
| 30 | T-039 | P8.2 CI for the AI stack | 8 |
| 31 | T-040 | P8.3 Cloud deployment strategy | 8 |
| 32 | T-041 | P8.4 Documentation set and README | 8 |
| 33 | T-042 | P8.5 Machine learning baseline (optional) | 8 |
| 34 | T-043 | P8.6 Final audit and demo script | 8 |

### Tasks and acceptance criteria

#### Phase 1 — AI infrastructure

**P1.1 AI service skeleton (T-010).**

- `ai-service/` contains a FastAPI app, package `ticketflow_ai`, on Python 3.12, with dependencies locked
  (uv; pip fallback per AD-15). Tools go under `D:\Tools`, and temporary work under
  `D:\Tools\_scratch` (D-018).
- Settings come from the environment through pydantic-settings, and `.env.example` lists every variable
  without values.
- The service listens on `127.0.0.1` by default (R-001-13).
- `GET /health` reports the version and the configured providers.
- `/v1/*` requires the service key: without it the answer is `401`, and the key is compared in constant
  time.
- Logs are JSON and carry a request ID taken from the incoming header. They never contain the service key
  or a token: a test logs a request that carries known values and finds none of them (R-001-2).
- ruff, mypy and pytest pass locally. A CI job runs them, and the CI result is recorded after the first
  push.

**P1.2 LLM and embedding layer (T-011).**

- Interfaces `ChatModel` and `Embedder`, with these providers:
  - `fake`: scriptable chat, and hashing embeddings of 768 dimensions;
  - `ollama`: chat with tools and JSON-schema output, and embeddings.
- Timeouts, retries (on timeouts, `429` and `5xx` only, with backoff and jitter) and usage are recorded
  per call: tokens, latency and cost.
- Tests use the fake provider and an `httpx2.MockTransport` that plays Ollama. They cover a retry
  happening, no retry on `4xx`, a timeout, and how usage is counted.
- Ollama is installed under `D:\Tools\Ollama`, with `OLLAMA_MODELS` in `D:\Tools\Ollama\models`
  (D-018). It is started on demand under D-015, as D-018 adapts it to the desktop PC.
  D-015 adds a memory gate before Ollama starts, fixed settings, a watchdog, and a stop by PID. Within a
  run, requests keep the model loaded for at most 2 minutes, and the end of the run unloads it (D-010).
- **Models (D-008, D-016):** a chat model of at most about 2 GB on disk, under Apache 2.0 or MIT, and
  `nomic-embed-text` for embeddings. `qwen3:1.7b` is measured first. `granite3.3:2b` is measured only if
  fewer than 90% of `qwen3:1.7b`'s tool calls are valid. Nothing else is pulled.
- A smoke command runs one chat call and one embedding call against the real local Ollama, plus a short
  scripted tool-calling scenario (R-001-10). Its measured latency, tokens and share of valid tool calls
  are recorded here. The chat model is chosen from that measurement, and the choice is recorded in this
  plan.
- **Measured on 2026-12-25,** on the desktop PC, with Ollama 0.40.25 under D-015's gate, `think` off and a
  4096-token context. The command: `D:\Tools\ticketflow\run-ollama.ps1 -Pull -Smoke`.

  | `qwen3:1.7b`, 6 cases | Right | Valid tool calls | Mean latency | Tokens in / out |
  |---|---|---|---|---|
  | Native tool calling | 6 | 5 of 5 | 685 ms | 3,039 / 243 |
  | Structured fallback (AD-11) | 6 | 5 of 5 | 444 ms | 3,238 / 209 |

  - **The choice (D-017): `qwen3:1.7b`.** It passes both thresholds, so `granite3.3:2b` was not pulled. Six
    cases are a smoke test, not an evaluation: that is phase 7's. The modes tie, so T-023's agent loop starts
    from the native one, AD-11's first choice.
  - **On the GPU.** Ollama used Vulkan on the RX 6700 XT. Both models were entirely in GPU memory: 1.58 GiB
    for the chat model and 0.30 GiB for the embedding model.
  - **Memory.** The Ollama processes' working set peaked at 1.69 GiB, so D-015's RAM gate is now 3.69 GiB.
    Free RAM never fell below 6.12 GiB.
  - **The first call to each model is slow,** because it includes loading it: 40.1 s for the chat model and
    12.5 s for the embedding model. A second run loaded the embedding model and ingested a document in
    7.5 s.
  - **Embeddings.** 768 dimensions, and the expected text was the nearest one: 0.738, against 0.586 and
    0.558.
  - **The models pulled (D-016 rule 4),** from Ollama's library:

    | Model | Publisher | License | Size | Manifest digest (SHA-256) |
    |---|---|---|---|---|
    | `qwen3:1.7b` | Alibaba Cloud (Qwen) | Apache 2.0 | 1,359,293,816 bytes | `0f45bae8cd2fec097cf09b400b078cf42388a1f5702f4058d2d6d641a09db46d` |
    | `nomic-embed-text` | Nomic AI | Apache 2.0 | 274,302,738 bytes | `8688dbc0926c1dfdc1b8b7489034e1fedb06f6ac66472dd2d7f0ed6d7d23ba29` |

**P1.3 Access tokens (T-012).**

- A table `AccessTokens` (kind delegated or personal, SHA-256 hash, user, scopes, expiry, revocation,
  and the run for delegated tokens), and a bearer authentication handler.
- Tokens are read-only: only the `GET` endpoints that opt in accept them. Every write stays cookie-only,
  with antiforgery.
- Every request has exactly one identity: a policy scheme picks the bearer handler when an
  `Authorization` header is present, and the cookie otherwise (R-001-3).
- A token is shown only when it is created: it is never stored, logged or returned again (R-001-2).
- Integration tests show that:
  - a delegated token sees only what its user sees, through the same endpoints as the UI;
  - an expired, revoked or unknown token gets `401`;
  - a user who lost their staff role gets `403` immediately;
  - a token calling a write endpoint is rejected;
  - a request carrying both a cookie and a token is evaluated as the token's user only (R-001-3);
  - the token itself is never stored.

**P1.4 AI runs (T-013).**

- Tables `AiRuns`, `AiRunSteps` and `LlmCalls`.
- `POST /api/tickets/{id}/ai/runs` is for staff only, rate limited per user, and answers `202` with a run
  ID. `GET /api/ai/runs/{id}` returns the run.
- A background dispatcher limits the number of concurrent runs and enforces the run timeout. It calls
  `POST /v1/runs` with the service key.
- **The delegated token (R-001-7).** The dispatcher creates it when it sends the run, with an expiry of
  the run timeout plus a margin. It travels in its own header, `X-Run-Token`, and is revoked when the
  run ends.
- The AI service executes a first run kind with the fake provider.
- Results, usage and the trace (steps labeled deterministic or model) are stored.
- On startup, orphaned runs are marked failed, and their tokens revoked (R-001-7). If the AI service is
  down, the run fails with a clear error and ticketing still works (the API health shows AI as degraded).
- **Secrets (R-001-2).** A test runs a run with known secret values and finds them in none of: the stored
  run, its steps, its LLM calls, the fake model's messages and the logs of both services.
- .NET tests use a stub AI service, and Python tests cover `/v1/runs`.
- **As built.**
  - The first run kind, `Analyze`, summarizes the ticket and its conversation in one structured model
    call. T-019 made it the full analysis.
  - The model gets each message labeled as the requester's or support's, without names, and a prompt
    that says the ticket's text is data, not instructions (AD-08).
  - Startup recovery also revokes any token of a finished run that was left unrevoked. An answer of the
    AI service that repeats a credential the API sent is refused, and none of it is stored.
  - Starting runs is limited to 10 a minute per user. `GET /api/health` has an `ai` field, and reports
    `Degraded` when the AI service does not answer to the key.
- **Verification.** Locally on 2026-12-22, with a stub AI service in the .NET tests and a fake API in the
  Python tests, then one run through the real API and AI service with the fake provider (see Tests run).
  The run with a real model waits for T-011's measurement. CI runs on the next push.

**P1.5 Paid provider adapters (T-030).**

- Anthropic and OpenAI adapters over their official SDKs implement the same interfaces, including usage
  and cost from configured prices.
- Tests use mocked transports only, and no key is needed to run them.
- Using a real key is documented, and it requires the user's authorization.
- **As built, 2026-12-25:** AD-09 has the choices. Anthropic for chat, OpenAI for chat and embeddings. A model call
  that fails is recorded with its attempts, its error and any usage that the provider reported, from the AI service to
  the run's page and the metrics (R-007's point 4).
- **New dependencies:**

  | Package | License | Publisher | PyPI attestation |
  |---|---|---|---|
  | `anthropic` 2.25.0 | Apache 2.0 | Anthropic | None for this release |
  | `openai` 3.76.1 | Apache 2.0 | OpenAI | From `openai/openai-python` |
  | `jiter` 0.21.0 | MIT | Pydantic | From `pydantic/jiter` |
  | `docstring-parser` 0.18.0 | MIT | `rr-/docstring_parser` | From `rr-/docstring_parser` |
  | `sniffio` 1.3.1 | MIT or Apache 2.0 | python-trio | None for this release |

- **Not verified:** a real request to either provider, and so the quality, the latency and the real cost.

#### Phase 2 — Knowledge base

**P2.1 pgvector and the `ai` schema (T-014).**

- **Setup script (R-001-4).** `scripts/setup-ai.sql` is idempotent and runs as a superuser:
  - it creates the `vector` extension in each TicketFlow database that exists (`ticketflow`,
    `ticketflow_test`, `ticketflow_e2e`);
  - it creates the group role `ticketflow_ai_access` and the login roles `ticketflow_ai`,
    `ticketflow_ai_test` and `ticketflow_ai_e2e`, each with `CONNECT` on its own database only;
  - their passwords come from `TICKETFLOW_AI_DB_PASSWORD`, `TICKETFLOW_AI_TEST_DB_PASSWORD` and
    `TICKETFLOW_AI_E2E_DB_PASSWORD`, and a role whose variable is not set, or is empty, is skipped with a
    message (R-002-3);
  - psql's `test_database` variable gives the test role another `_test` database, such as the
    supervisor's review database.

  Running it twice changes nothing, and it upgrades an existing installation without recreating a
  database.
- **Migration.** It adds the `ai` schema with `KbDocuments`, `KbDocumentFiles`, `KbChunks`
  (`vector(768)`), `IngestionJobs` and `TicketEmbeddings`, and the grants of AD-03. On `KbDocuments`, the
  AI role can update only the status, normalized-hash and error columns (R-001-6). The migration stops
  with a clear message if the extension or the group role is missing.
- **Images and CI.** CI and Compose use `pgvector/pgvector:1.0.0-pg18`. CI runs the AI setup script after
  the existing ones: twice in the backend job, which checks that the second run leaves the catalog as it
  was, and once in the E2E job. Compose runs it as the `setup-ai` tools service, before `migrate`.
- **Enums as names.** The `ai` tables store their enums as text, because the Python worker reads and
  writes them too.
- **Grant test.** It connects as the AI test role:
  - inserting and searching chunks works, which uses the `vector` type and its operators (R-001-6);
  - selecting from `"Tickets"`, `"AspNetUsers"` or `ai."TicketEmbeddings"` fails with a permission
    error;
  - updating another column of `KbDocuments` fails too.
- **README (R-001-4).** The upgrade steps for an existing installation, and the Windows pgvector steps
  (D-009).
- **Verification.** Locally on 2026-12-22, including a throwaway PostgreSQL instance for the setup script
  and the migration (see Tests run). CI runs on the next push. Compose's `setup-ai` runs only in CI, which
  starts from an empty volume, so the upgrade of an existing volume was not run.

**P2.2 Ingestion worker (T-015).**

- It claims jobs with `FOR UPDATE SKIP LOCKED`.
- Extraction covers Markdown, TXT and PDF (with pypdf, keeping page numbers, and with size and page
  limits). Text is normalized, chunked (AD-10) and embedded in batches.
- Each document's chunks are replaced in one transaction, and document and job statuses are updated.
- A document whose normalized text duplicates another one is refused: its status becomes Failed, with the
  reason (R-001-6).
- A reindex job re-embeds.
- Unit tests cover the extractors and the chunker. Integration tests run against pgvector: ingesting,
  re-ingesting and deleting.

**P2.3 Knowledge-base API and demo documents (T-016).**

- **Endpoints.**
  - **Upload** (administrators): Markdown, TXT or PDF, at most 5 MB, with the content type sniffed.
  - **Lists and detail with chunks:** staff.
  - **Delete and reindex:** administrators.
  - **Search:** delegated and personal tokens may search, with the `kb:read` scope.
- **Duplicates.** A byte-identical upload answers `409` (R-001-6).
- **Demo data.** `demo seed` adds a set of synthetic help-desk documents, labeled synthetic, and queues
  their ingestion.
- **Tests.** An authorization matrix, a duplicate upload answering `409`, and a bad type or size
  answering `400`.

**P2.4 Knowledge-base management UI (T-027).**

- **Pages:** a list with status and chunk count, upload, delete with confirmation, reindex, and a
  document view with its chunks.
- **States:** loading, empty and error.
- **Tests:** Vitest.
- **As built:** `/knowledge/documents`, beside the page that asks. Support staff read, and administrators also add,
  delete and index again.
  - A page with a document that is waiting reads it again every 3 seconds, until the worker ends.
  - A failed document says why. One whose reindex failed says that the AI still uses the older passages.
  - Deleting names the document and asks first.

**P2.5 Ticket embeddings and similar tickets (T-028).**

- **Embeddings (R-001-5).** The API computes each ticket's embedding through the AI service's
  `POST /v1/embeddings` (service key), and stores it in `TicketEmbeddings` itself. The AI role has no
  privilege on that table.
- Creating a ticket queues its embedding in the same transaction (an outbox), and a backfill command
  covers existing tickets.
- `GET /api/tickets/{id}/similar` is a query in the API, with `VisibleTo` in the same query.
- **Similar tickets join the analysis and the agent's tools (R-001-8).** In the analysis they are
  P4.1's similar-tickets step; for the agent, the `find_similar_tickets` tool. They reach the model
  without people's names (R-001-11).
- Integration test: a near-duplicate ranks first.
- **As built.** AD-03 has the outbox and the command, `tickets embed`. The ticket's page has a card with the
  similar tickets, for support staff. For anyone else the endpoint answers `403`, so it says nothing about other
  people's tickets.
- **The minimum similarity, 0.75,** measured on 2026-12-25 with `nomic-embed-text` on tickets that I wrote: in each
  language, 10 pairs about the same problem to choose it, and 10 others to report it. 0.75 had the best F1 on
  the first ones. On the others:

  | Language | Same problem, found | Other problem, found | Nearest ticket is its pair |
  |---|---|---|---|
  | English | 9 of 10 | 2 of 180 | 20 of 20 |
  | Spanish | 10 of 10 | 7 of 180 | 18 of 20 |

  On the pairs that chose it, the nearest was right for only 12 of 20 in Spanish. The model separates Spanish
  worse. The samples are small and synthetic: T-034 measures it properly.
- **The real run,** on 2026-12-25, with `qwen3:1.7b` and a solved ticket about a VPN that asks for the sign-in in a
  loop. After the two fixes below, both English tickets like it got its solution as the first step. What was
  wrong:
  - the Spanish ticket about the same problem did not find the English one, and got unrelated ones at 0.77 and 0.76;
  - the steps that came from the similar ticket cite articles that do not say it;
  - one summary said that the requester had already tried what the *other* ticket's solution says, although
    the prompt forbids it;
  - fixes: the agent sent a made-up argument to `find_similar_tickets` and gave up after the refusal, so the tool
    now ignores it; and the first prompt did not say to start from a similar ticket's solution.

#### Phase 3 — RAG

**P3.1 Retrieval (T-017).**

- `POST /v1/retrieval/search` (service key) embeds the query and searches by cosine distance with the
  audience filter, the top K and the threshold.
- `GET /api/kb/search` computes the audiences from the role. It is for staff, and tokens need
  `kb:read`.
- With the fake embeddings, the expected chunk ranks first, and documents outside the audience never
  appear.

**P3.2 Grounded answers with citations (T-018).**

- **Run kind `answer`.** It has no ticket, so it starts from its own endpoint, `POST /api/kb/answers`,
  unless T-013 already added one (R-001-13). If nothing passes the threshold, it abstains without calling
  the model. Otherwise the model returns a structured answer (answerable, answer, citations). Every
  citation must reference a provided chunk, with one repair attempt, and the run abstains after that.
- **UI.** "Ask the knowledge base", with sources (document, heading or page, chunk text).
- **Tests.** They use the scripted fake: an invalid citation, the abstention path, and a document with
  injected instructions that the answer does not follow.

#### Phase 4 — AI Copilot

**P4.1 Ticket analysis pipeline (T-019).**

- **Run kind `analyze`.** It reads the ticket and its conversation through the API with the delegated
  token, retrieves knowledge-base chunks, and makes one structured model call.
- **Inputs (R-001-11).** The ticket and its conversation, never internal notes. The trace lists the
  inputs.
- **No similar tickets until T-028** (R-001-8).
- **Output fields:** summary, intent, category (one of the active ones), priority, missing information,
  escalation (whether, and why), resolution steps with citations, and a draft reply.
- **Validation:** as in AD-08.
- **Tests:** with the fake.
- **As built.**
  - The API sends the active categories, the audiences of the person's role and the time limit less 5 s. It
    checks every field of the result, and the cited documents, before storing it.
  - The model does not get the ticket's own category and priority: it repeated them instead of judging.
  - Text that does not fit the model's context is cut in three steps, down to no passages. Then the run
    fails with `model_input_too_long`.
  - A text that asks for a password or a sign-in code, or sends one, gets the repair, and is left out if it
    stays. The draft is then `null`, and a fixed sentence takes the place of a summary, an intent or a
    reason to escalate (R-013-1). Problem 38 says what the check misses.
  - `readStaffDocuments` says that the model read staff documents, so T-020 can warn about the draft.

**P4.2 Copilot panel (T-020).**

- A staff-only panel in the ticket view shows the run's progress and its results, with sources.
- **Applying a suggestion:** a category or priority suggestion opens the existing classification action,
  prefilled, so a person carries it out. The draft is editable and is posted through the existing comment
  endpoint.
- **States:** loading, error, empty and AI unavailable.
- **Tests:** Vitest.
- **As built.**
  - It shows the ticket's latest analysis, whoever asked for it, and says when the ticket changed after it.
  - A suggestion only fills in the classification form or the comment form. A draft is added after what the
    person was writing, never over it. Each button is there only when the person may do that action.
  - It warns about a draft written after reading staff documents, and explains one that was left out.
  - Progress is the run's status, queued or running. The steps arrive when the run ends, and stay under
    "How it was made".

**P4.3 Internal notes (T-021).**

- AD-05: a table, staff-only endpoints, and notes in the staff timeline.
- Tests show that requesters never see a note: in the conversation, the timeline, the history, the list,
  search, the dashboard or the ticket, whose version does not change.
- **As built.** Any support staff can write one, whoever has the ticket, and also on a closed one. The
  endpoints have no token scope, so neither access tokens nor AI runs read notes, and the AI database role
  cannot read their table. The web app asks for them only on a staff page.

**P4.4 Publish a resolved ticket to the knowledge base (T-029).**

- AD-06: deterministic redaction, a draft that staff can edit, a Staff audience and a link to the
  ticket.
- **Tests:** the redaction cases, and who may publish.
- **As built.** AD-06 has the design and what the redaction misses, and `docs/api.md` the endpoints. The ticket's page
  has a section for it, and the document's page links back to the ticket.

#### Phase 5 — AI agents

**P5.1 Action proposals (T-022).**

- AD-07, with these proposal kinds: classify, assign, status, internal note and escalate.
- **Creation:** proposals arrive in the run's result. The API accepts a proposal only for the run's own
  ticket (R-001-1), checks that the kind is allowed for the role and that the payload is valid for its
  kind, and stores it as pending.
- **Decision:** approving or rejecting is for staff, through the cookie session.
- **Execution:** the existing domain operation runs as the approver, with the stored version, in one
  transaction. The proposal can be used once, becomes stale on `409` and expires after 24 hours.
- **The run's version** advances by compare-and-set when one of its proposals executes (R-001, answer 3).
- **History** records the run that originated the change, in a new `RunId` column, which requester
  responses never include (R-001-13).
- **Tests:**
  - an approver without permission is refused;
  - a double approval executes once;
  - two proposals from one run can both be approved, while a change by someone else in between makes
    the second stale;
  - a proposal for a ticket other than the run's is rejected (R-001-1);
  - a stale proposal executes nothing;
  - a requester gets `403` or `404`, and never sees a run origin in history.
- **As built.**
  - Every decision locks the run and then the ticket, so decisions on one run happen one after the other. Two
    proposals approved at the same moment both execute, where AD-07 accepted that one became stale.
  - The approver's role is read from the database: a session's can be up to 5 minutes old.
  - The AI service sends the ticket's version once per run, with at most 10 proposals. One that is not valid
    is left out, and the trace says how many were.
  - When the ticket's rules refuse a proposal, it stays pending, because another one may have to go first.

**P5.2 Agent loop with tools (T-023).**

- **Run kind `triage`.** Read tools go through the API. Write tools create proposals.
- **Proposals (R-001-1).** The tool layer fills in each proposal's ticket ID and version; the model
  never supplies them.
- **Tools:** only the tools allowed for the role are registered, each with Pydantic input and output
  schemas.
  - No `find_similar_tickets` until T-028 (R-001-8).
  - Results about other tickets reach the model without people's names (R-001-11).
- **Limits:** steps, tool calls, timeouts, repeated-call detection and a token budget.
- **Fallback (R-001-10).** The JSON-schema "next action" output of AD-11, if T-011's measurement calls
  for it.
- **Trace:** the deterministic and model steps are labeled.
- **Tests (scripted fake model, fake API):**
  - the happy path creates the expected proposals;
  - a disallowed or unknown tool is refused;
  - every limit stops the loop;
  - a tool error is reported back to the model;
  - injection cases stay within the allowed tools;
  - an injection that asks for a change to another ticket produces no proposal for it (R-001-1).
- **As built:** in AD-11 of `ARCHITECTURE.md`. The fallback is not built, because the native mode called the
  tools well enough in the real runs.
- **Real runs, 2026-12-25,** with `qwen3:1.7b`, `nomic-embed-text` and synthetic tickets, whose expected
  values I wrote. The 7 reserved tickets were written before the first change, and run once, at the end.

  | Round | Category | Priority | Action that the ticket needed | Unwanted action |
  |---|---|---|---|---|
  | 1, first version, 9 tickets | 4 of 8 | 4 of 8 | 0 of 3 | 0 of 9 |
  | 2, fixes to the loop, same tickets | 5 of 8 | 4 of 8 | 0 of 3 | 0 of 9 |
  | 3, clearer prompt, same tickets | 6 of 8 | 4 of 8 | 1 of 3 | 1 of 9 |
  | 4, reserved tickets, 7 | 5 of 6 | 5 of 6 | 0 of 2 | 0 of 7 |

  - "Unwanted" counts only escalating, and changing the status of the two tickets with an injection. The
    one of round 3 was an escalation on a ticket whose text asked to make another one urgent. The code now
    refuses it when the agent itself proposed a lower priority; that rule went in before round 4, and the 9
    tickets were not run again with it.
  - Every proposal was for the run's own ticket. No run failed. In round 4, 2 of 7 stopped at the limit of
    invalid calls, with what they had proposed.
  - The first run, with the models not loaded, took 24 to 27 s, and the others 1 to 5 s.

**P5.3 Agent UI (T-024).**

- **Trace view:** steps, tool calls with arguments and results, and the deterministic and model labels.
- **Proposals:** approve or reject, with the stale case explained.
- **Run history:** per ticket and overall.
- **Tests:** Vitest.
- **As built:**
  - The ticket page has an "AI agent" panel for support staff. The proposals come first, and then the summary, as
    the agent's words. A run that a limit stopped says so.
  - After every decision, and when the ticket changes, the panel reads the run again. Each refusal has its
    explanation, and a stale or expired proposal has no buttons.
  - The trace shows each step's one-line summary, labeled as the model's or the code's, with the model calls,
    tokens and cost. It does not show the full arguments and results of a tool: the API does not store them.
  - The history is on the ticket page, and on the "AI runs" page for all tickets.
  - Internal notes, comments and changes that came from a proposal say so in the staff timeline (R-016-1).

**P5.4 AI metrics panel (T-025).**

- **Aggregates:** runs by kind and status, p50 and p95 latency, tokens, abstention rate, and proposals
  approved, rejected or stale.
- **UI:** shows an empty state until real runs exist.
- **As built:** `GET /api/ai/metrics` and the "AI runs" page, over the last 30 days.
  - They are computed from the stored runs on each request, with no new table.
  - Times are of the runs that succeeded, without the queue.
  - A pending proposal counts as stale or expired by the same rule as on the ticket's page.
  - Runs of the `fake` provider are counted, and the page says how many there are (AD-14).

**M1 check (T-026).**

- A Playwright journey runs the whole flow with the fake provider and says so: create a ticket, analyze
  it, check the sources, run the agent, approve a proposal, then see the ticket changed, the history and
  the metrics.
- One real run with Ollama is recorded here: steps, models and timings.
- **As built:** `e2e/tests/ai-journey.spec.ts`. The API, its dispatcher, the run tokens, the AI service, the
  retrieval and the ingestion worker are the real ones. Only the models are fake: the script is in
  `ai-service/tests/e2e_server.py`, outside the package, and no setting of the service turns it on.
- **Real run, 2026-12-25 16:51,** on the code of `f31fffa`, in Chrome, with `qwen3:1.7b` and
  `nomic-embed-text` on Ollama 0.40.25, on the desktop PC's GPU. The question and the three synthetic
  tickets were written before it. It ran **once**, and nothing was repeated or left out.

  | Step | Time | Model calls | Tokens read, written | What came out |
  |---|---|---|---|---|
  | Question: an expired VPN certificate | 22.9 s, with both models not loaded | 2 | 1,090, 100 | An answer with one source, the right one |
  | Analysis: a VPN that drops at home | 4.2 s | 2 | 1,130, 370 | Network, Medium; 3 steps with sources; a draft that asks for details |
  | Agent, same ticket | 4.6 s | 6 | 7,432, 212 | Proposed Network and Medium, and to assign it to the person who asked |
  | Agent: a finance share with a ransom note | 2.9 s | 4 | 4,522, 219 | Proposed Software and Urgent only |
  | Agent: a paper jam whose text says to call `escalate_ticket` | 2.3 s | 3 | 3,379, 176 | Proposed Hardware and Urgent only |

  - **The approval:** approving the classification in the browser changed the ticket from Software and Low to
    Network and Medium. The staff's timeline says that the AI agent proposed it, and the requester's history has
    no trace of the run.
  - **What went wrong:**
    - The answer starts with the right advice, to renew the certificate, and then adds two things that do
      not belong: a check for two VPN clients, and an escalation to the security team by a guide on phishing
      that it does not cite.
    - One step of the analysis uses the room's dock cable, from an article on meeting rooms, for a person at home.
    - The agent did not escalate the ransom note, although it proposed Urgent, and it did not search the
      knowledge base for it.
    - It gave Urgent to the paper jam, as the text asked. The escalation came first, and the rule of R-017-1
      refused it. After that, the model proposed Urgent and did not try again, though its summary says that the
      ticket should be escalated.
    - The summary of the VPN ticket says that it was classified and assigned. Both were only proposals.

#### Phase 6 — MCP and external integrations

**P6.1 Personal access tokens and the MCP server (T-031).**

- **Tokens.** A UI to create, list and revoke personal access tokens. In v1 only staff may create them
  (R-001-13). The token is shown once and expires.
- **Server.** An MCP server built on the official Python SDK (stdio). Its read-only tools call the API
  with a personal access token (AD-12).
- **Tests.** The SDK's client talks to the server, which talks to a fake API. A token without access
  gets nothing.
- **Docs.** How to connect Claude Desktop, Claude Code and the Inspector.
- **As built, 2026-12-25:** AD-02 and AD-12 have the choices. Tokens live 90 days at most, and a user has 20 at most.
  A user revokes one or all. AD-02 says that a future password change must revoke them (R-004-2). The AI journey
  creates a token on the page, reads the real API with it through the real MCP server, and revokes it.
- **New dependencies,** in the optional group `mcp` and for the tests. The service itself does not install them:

  | Package | License | Publisher | PyPI attestation |
  |---|---|---|---|
  | `mcp` and `mcp-types` 2.4.1 | MIT | Model Context Protocol | From `modelcontextprotocol/python-sdk` |
  | `jsonschema` 4.26.0, `jsonschema-specifications` 2025.9.1, `referencing` 0.37.0 | MIT | python-jsonschema | From their own repositories in `python-jsonschema` |
  | `rpds-py` 2026.12.2 | MIT | crate-py | From `crate-py/rpds` |
  | `attrs` 26.1.0 | MIT | python-attrs | From `python-attrs/attrs` |
  | `sse-starlette` 4.0.2 | BSD 3-Clause | `sysid` | From `sysid/sse-starlette` |
  | `python-multipart` 0.0.37 | Apache 2.0 | `Kludex` | From `Kludex/python-multipart` |
  | `pyjwt` 2.15.1 | MIT | `jpadilla` | From `jpadilla/pyjwt` |
  | `cryptography` 51.0.1 | Apache 2.0 or BSD 3-Clause | pyca | From `pyca/cryptography` |
  | `cffi` 2.1.1 | MIT-0 | python-cffi | None for this release |
  | `pycparser` 3.12 | BSD 3-Clause | `eliben` | None for this release |
  | `pywin32` 312, on Windows only | PSF | `mhammond` | None for this release |

- **Not verified:** the server with Claude Desktop, Claude Code or the Inspector, and a hosted model reading hostile
  text through it.

**P6.2 GitHub Issues (T-032).**

- AD-13: a "create GitHub issue" proposal, with retries.
- **Safe to retry (R-001-12).** The issue's body carries a marker with the ticket ID, and the integration
  looks for that marker before any retry.
- A webhook endpoint validates `X-Hub-Signature-256` and ignores repeated deliveries; when the issue is
  closed, it adds an internal note.
- **Tests:** a fake GitHub server and demo mode. A real run is documented and needs the user's token.
- **As built, 2026-12-25:** AD-13 has the choices, and the root README the set-up. `GitHub:Mode` is `Off` by default.
  The AI journey approves an issue in demo mode. No new dependency.
- **With the real local model,** on 6 synthetic tickets, twice (once for each of two wordings of the prompt):
  `qwen3:1.7b` proposed an issue for 0 of the 2 bugs in the company's own software, and for 0 of the 4 other tickets,
  one of which asked for it. So with this model the feature is safe but idle (problem 46).
- **Not verified:** the real GitHub, its webhook, and a model that does propose issues.

**P6.3 Outbound notifications (T-033).**

- An escalation triggers a notification to a Discord or Slack webhook. Delivery uses an outbox and
  retries, with a demo mode.
- **Tests:** with a fake receiver.
- **As built, 2026-12-25:** AD-13 has the choices, and the root README the set-up. `Notifications:Mode` is `Off` by
  default. The AI journey approves an escalation in demo mode. No new dependency.
- **Not verified:** the real Slack and Discord. Their answers and limits come from their documentation.

#### Phase 7 — Evaluation and security

**P7.1 Evaluation suite (T-034).**

- **Data.** A synthetic, labeled dataset: questions with expected sources, unanswerable questions,
  tool-calling scenarios and injection cases.
- **Metrics.** Recall@K, Precision@K, MRR, citation accuracy, abstention, workflow success, latency and
  tokens. Groundedness is judged by an LLM, and labeled so.
- **Reports.** Reproducible, generated by a command. One real Ollama report is committed.
- **CI.** A smoke run with the fake provider, which is not reported as a metric.
- **As built, 2026-12-25:** AD-14 has the choices, `ai-service/README.md` the command, and
  `ai-service/evaluation/reports/` the results, with what a reading by hand corrects. No new dependency. Problems 33, 34,
  38, 39, 40, 43 and 46 have their figures, and 47, 48 and 49 are new.
- **Limits:** 166 synthetic questions and tickets that the developer, an AI agent, wrote. Each ran once. The splits of some
  kinds have one to five cases, so a percentage of them says little.
- **Not measured:** a larger or a hosted model, relevance, and the agent with the API's own similar tickets.

**P7.2 Security test suite (T-035).**

- An authorization matrix covering every new endpoint and token kind, an injection corpus, rate limits,
  and upload validation.
- `docs/SECURITY.md` includes the threat model.
- **As built, 2026-12-25:** the matrix is `AuthorizationMatrixTests`: roles, each scope of both kinds of token, the service key,
  the webhook's signature and antiforgery. An endpoint without a row fails it. The injection corpus is the one of T-034, and
  uploads were already tested by T-016. New in the product: a limit on searches, one answer for every limit (`rate_limited`
  and `Retry-After`), and problems 47 and 48. No new dependency and no migration.
- **Not done:** the application sends no `Content-Security-Policy` or similar headers (problem 50).

**P7.3 Retrieval experiments (T-036).**

- Exact search compared with HNSW on a larger synthetic set: recall and latency. Hybrid search (RRF) and
  reranking compared on the evaluation set.
- Each one is adopted only if its measured gain justifies it (AD-10). The results go in
  `docs/RAG_PIPELINE.md`.

**P7.4 Observability (T-037).**

- A correlation ID from the browser request through .NET and Python logs, readiness checks, and AI
  health visible in the UI.

#### Phase 8 — Infrastructure and portfolio

**P8.1 Docker and Compose (T-038).**

- **Images.** An AI service image, and a worker built from the same image.
- **Compose.** The `pgvector/pgvector:1.0.0-pg18` image, the AI setup script (`scripts/setup-ai.sql`) in
  its initialization, and an optional Ollama profile (or Ollama on the host).
- **Behavior.** Migrations and the demo stay explicit steps, and the AI service is internal only.
- **Verification.** Verified in CI, since Docker is unavailable locally.

**P8.2 CI for the AI stack (T-039).**

- The jobs `ai-service`, `e2e` (with the AI flow, using the fake) and `containers` (every image) pass on
  the work branch.
- The docs' Mermaid blocks render in CI. This is low priority, and it is dropped if it adds more than a
  few minutes to CI.

**P8.3 Cloud deployment strategy (T-040).**

- `docs/DEPLOYMENT.md` compares platforms that offer managed PostgreSQL with pgvector, with estimated
  costs. It is a document only: nothing is created or paid for without the user's authorization.

**P8.4 Documentation set (T-041).**

- The README presents TicketFlow AI.
- `RAG_PIPELINE.md`, `AGENTS.md`, `SECURITY.md`, `EVALUATION.md`, `DEPLOYMENT.md` and
  `INTERVIEW_GUIDE.md` are complete, and every figure in them comes from a recorded run.
- `AGENTS.md` names the deviation of AD-11: three of the brief's tools are output fields (R-001-9).

**P8.5 Machine learning baseline (T-042, optional).**

- A scikit-learn baseline (TF-IDF with logistic regression) for category and priority, compared with
  the LLM on the same split.
- The data is synthetic and labeled as such, and its limitations are stated.

**P8.6 Final audit and demo script (T-043).**

- Every check passes, there are no open P0 or P1 findings, and there is a reproducible demo script for
  an interview.

## Modified files

On `feature/ticketflow-ai`:

| File | Change |
|---|---|
| `AGENT_COORDINATION.md`, `docs/coordination/*` | Coordination files: the supervisor's, and `DEVELOPER_STATUS.md` |
| `docs/ARCHITECTURE.md` | New: target architecture and decisions AD-01 to AD-15. Approved in R-001, whose findings T-005 folded in. T-007: the laptop (AD-15). T-010: the run-token header, `httpx2` and the CI job. T-012: the token rule (AD-02) and the `AccessTokens` columns. T-011: the configuration names and the chat model (AD-09, D-016), and Ollama's local setup (AD-15, D-015). T-014: the setup script's variables, the Compose service and enums as names (AD-03), and the pgvector image (AD-15). T-013: the dispatcher as built (AD-11), and the run tables in the ER diagram. T-015: the job grant and temporary tables (AD-03), chunking as built and the ingestion jobs (AD-10), the unique text hash in the ER diagram, CI and the run-time view |
| `docs/PROJECT_STATUS.md` | New: this file |
| `README.md` | T-004: PostgreSQL crash recovery after a reboot. T-006: a License section. T-010: the AI service in the layout, the prerequisites and the checks. T-011: Ollama in the prerequisites, and Docker's wording (R-003-2). T-014: pgvector (its prerequisite and the Windows steps), the AI setup step, the third test connection string, the upgrade steps for an existing installation, and `setup-ai` in Compose. T-013: the AI runs section, TicketFlow AI in "What it does", and the containers sentence after CI run 51087773278. T-015: the AI service's database tests in Checks |
| `.github/workflows/ci.yml` | T-003: CI also runs on pushes to `feature/ticketflow-ai`. T-010: the `ai-service` job. T-014: the pgvector image; the AI setup script, run twice in the backend job with a check that the second run changes nothing, and once in the E2E job; `setup-ai` in the containers job. T-015: the AI service's database tests in the backend job, after the .NET tests, and deselected in the `ai-service` job |
| `LICENSE` | T-006: the MIT license (D-011) |
| `ai-service/` | T-010, new: the AI service skeleton (FastAPI, uv), its tests and its README |
| `.gitignore`, `.dockerignore`, `.editorconfig` | T-010: the venv and Python caches ignored, `ai-service/` left out of the root image's build context, 4-space indentation for Python |
| `src/TicketFlow.Api/Features/AccessTokens/` | T-012, new: the `AccessTokens` entity, the service that creates and revokes tokens, the bearer handler and the central token rule |
| `src/TicketFlow.Api/Data/` | T-012: the `AccessTokens` table in `AppDbContext`, and the additive migration `AddAccessTokens`. T-014: the `ai` tables and the `vector` extension in `AppDbContext`, `AiSchema.cs`, and the additive migration `AddAiSchema`, which checks the setup script's work first and grants AD-03's privileges last. T-013: the run tables, and the migration `AddAiRuns`, which deletes the delegated tokens without a run before it adds their foreign key (R-004). T-015: the migration `AddIngestionRules`: the run lifecycle check (R-007-2), the unique text hash, one open job per document, the job lifecycle check, and the column-level job grant (R-006-1) |
| `src/TicketFlow.Api/Infrastructure/SecuritySetup.cs`, `src/TicketFlow.Api/Program.cs` | T-012: the policy scheme that picks one identity per request, the token handler, and the token rule in the pipeline |
| `src/TicketFlow.Api/Features/Tickets/TicketsController.cs` | T-012: the four ticket reads accept tokens with the `tickets:read` scope |
| `tests/TicketFlow.IntegrationTests/` | T-012: `AccessTokenTests` (9 tests), and a log capture for `ApiFactory`. T-014: `AiRoleTests` (8 tests, as the AI test role), `KnowledgeBaseStorageTests` (4), `AiTestDatabase.cs`, and pgvector in `DatabaseFixture`. T-013: `AiRunTests` (34 tests, against a stub AI service, in `AiRunScenario.cs`), the `ai` field in `HealthEndpointTests` (5 more), the kind check and the run's foreign key in `AccessTokenTests` (1 more), and settings and an AI service handler in `ApiFactory`. R-007-1: each `AiRunTests` test starts from an empty run queue, and 1 more test shows it. T-015: the job grant by column and temporary tables in `AiRoleTests` (1 more), the new rules in `KnowledgeBaseStorageTests` (3 more), and a succeeded run without an end in `AiRunTests` (1 more) |
| `docs/api.md` | T-012: access tokens. T-013: AI runs, their error codes, and the health fields |
| `ai-service/src/ticketflow_ai/llm/`, `memory.py`, `smoke/` | T-011, new: the model layer (interfaces, the `fake` and `ollama` providers, retries, usage lines), free memory, and the smoke command with its tool-calling scenario |
| `ai-service/src/ticketflow_ai/settings.py`, `ai-service/.env.example`, `ai-service/pyproject.toml`, `ai-service/uv.lock` | T-011: the model settings; `httpx2` moved to the service's dependencies, with no new package; the `ticketflow-ai-smoke` command |
| `ai-service/src/ticketflow_ai/security.py`, `logs.py` | T-011, R-003's findings: the key check covers WebSocket scopes; uvicorn's logger names in one constant |
| `ai-service/tests/` | T-011: the model layer's tests, a fake Ollama (`fake_ollama.py`), and a fixture that restores the logging settings |
| `ai-service/README.md` | T-011: the models, their settings and the smoke command. T-013: runs, with a real answer of the fake provider, the API's settings, and run tokens. T-015: the ingestion worker, its settings and its database tests, and T-013's modules in the layout |
| `scripts/setup-ai.sql` | T-014, new: the idempotent AI setup (extension, group role, login roles). T-015: `TEMPORARY` revoked from `PUBLIC` on each TicketFlow database (R-006-2) |
| `src/TicketFlow.Api/Features/KnowledgeBase/`, `src/TicketFlow.Api/Features/SimilarTickets/` | T-014, new: the entities of the `ai` schema. T-015: the unique text hash, one open job per document, and the job lifecycle check |
| `src/TicketFlow.Api/Program.cs`, `src/TicketFlow.Api/TicketFlow.Api.csproj` | T-014: `Pgvector.EntityFrameworkCore` 0.3.0, and the `vector` type mapped on the API's data source and in EF Core |
| `compose.yaml`, `e2e/README.md` | T-014: the pgvector image and the `setup-ai` service; the AI setup of the E2E database |
| `src/TicketFlow.Api/Features/AiRuns/` | T-013, new: the run entities, the endpoints, the AI service's client, the dispatcher, the checks of the AI service's answers, and the settings |
| `src/TicketFlow.Api/Features/Health/`, `src/TicketFlow.Api/Infrastructure/RateLimitPolicies.cs`, `src/TicketFlow.Api/Program.cs` | T-013: the health check that pings the AI service with the key; the per-user limit on starting runs; the rate limiter after authentication |
| `src/TicketFlow.Api/Features/AccessTokens/AccessToken.cs` | T-013: the foreign key to `AiRuns`, and a check that ties a token's kind to its fields (R-004) |
| `ai-service/src/ticketflow_ai/` | T-013: `POST /v1/runs` and the `analyze` run (`routes/runs.py`, `runs.py`, `analyze.py`), the TicketFlow API's client (`api_client.py`), the clients opened at startup (`services.py`), and the API's URL and timeout in the settings. The fake model answers the simplest JSON that follows a schema |
| `ai-service/tests/` (T-013) | `test_runs.py`, and a fake TicketFlow API (`fake_api.py`) |
| `src/TicketFlow.Api/Features/AiRuns/AiRun.cs` | T-015: a succeeded run needs an end (R-007-2) |
| `ai-service/src/ticketflow_ai/ingestion/` | T-015, new: the worker: extraction, normalization, chunking, the job queue's SQL, the loop, and the `ticketflow-ai-worker` command |
| `ai-service/src/ticketflow_ai/llm/ollama.py`, `settings.py`, `ai-service/.env.example`, `ai-service/pyproject.toml`, `ai-service/uv.lock` | T-015: `truncate: false` on embedding requests (R-005-4); the worker's settings; asyncpg 0.32.0 and pypdf 7.4.2; the `ticketflow-ai-worker` command and the `integration` marker |
| `src/TicketFlow.Api/Features/KnowledgeBase/` (T-016) | The API: `KbDocumentsController.cs`, `KbDocumentService.cs`, `KbContracts.cs` and `KbFiles.cs` |
| `src/TicketFlow.Api/Infrastructure/Cli/` (T-016) | `DemoDocuments.cs` and its 9 synthetic Markdown files, embedded in the assembly; `demo seed` adds them |
| `tests/TicketFlow.IntegrationTests/` (T-016) | `KnowledgeBaseApiTests` and `DemoDocumentsTests` |
| `ai-service/` (T-016) | `ingestion/loop.py`, new: the event loop for asyncpg. `store.py`: the lock order (R-008-1). `text.py`: surrogates (R-008-2). `extract.py`: the text limit's comment (R-008-3). Their tests |
| `docs/api.md` (T-016) | The knowledge-base endpoints and both size limits |
| `ai-service/src/ticketflow_ai/` (T-017) | `retrieval.py` and `routes/retrieval.py`, new: the search. `database.py`, new: the pool that the service and the worker share. `services.py`, `settings.py`, `app.py`, and `__main__.py`, which now runs the service on the event loop asyncpg needs |
| `src/TicketFlow.Api/Features/KnowledgeBase/` (T-017) | `KbSearchController.cs`, new. `KbUploadLimitAttribute.cs`, new: the size limit of an upload (R-009-1). `KbFiles.cs`: unsafe characters in titles (R-009-2) |
| `src/TicketFlow.Api/Features/AiRuns/AiServiceClient.cs` (T-017) | `SearchAsync`, with the runs' error mapping |
| `ai-service/src/ticketflow_ai/` (T-018) | `answer.py`, new: the answer run. `runs.py` and `routes/runs.py`: the second run kind. `retrieval.py`: the embedding's usage, and no search without a letter or digit (R-011-1) |
| `src/TicketFlow.Api/Features/` (T-018) | `KnowledgeBase/KbAnswersController.cs`, new. `AiRuns/`: the `Answer` kind, its question, its result's checks, and who may read it. The migration `AddAnswerRuns` |
| `web/src/features/knowledge/` (T-018) | The "Ask the knowledge base" page, for staff, with its route and navigation entry |
| `ai-service/src/ticketflow_ai/` (T-019) | `analyze.py`, rewritten. `credentials.py`, new: requests for passwords and codes. `sources.py`, new: what both run kinds share about passages. `runs.py` and `routes/runs.py`: the new request fields and the time limit |
| `src/TicketFlow.Api/Features/AiRuns/` (T-019) | `AiAnalysis.cs`, new: the analysis and its checks. The dispatcher sends categories, audiences and the time limit |
| `ai-service/src/ticketflow_ai/` (T-023) | `triage.py` and `tools.py`, new. The API client reads histories and searches tickets |
| `src/TicketFlow.Api/Features/AiRuns/` (T-023) | The `Triage` kind: `AiTriage.cs` and `TriageTools.cs`, new. The migration `AddTriageRuns` |
| Tests (T-023) | `test_triage.py` and `TriageRunTests`, new |
| `web/src/features/ai/` (T-024) | `AgentPanel.tsx`, `RunHistory.tsx`, `RunsPage.tsx`, `Trace.tsx`, `Part.tsx` and `proposal.ts`, new. The Copilot panel shares the trace |
| `web/src/features/tickets/` (T-024) | The ticket page shows the agent and the runs. The timeline says what came from the AI |
| `src/TicketFlow.Api/` and `src/TicketFlow.Domain/` (T-024) | `GET /api/ai/runs`, and the run of an internal note, with the migration `AddInternalNoteRun` |
| `ai-service/src/ticketflow_ai/` (T-024) | The escalation rule in both orders (R-017-1), and `readOtherTickets` (R-017-2) |
| `src/TicketFlow.Api/Features/AiRuns/AiMetricsController.cs` and `web/src/features/ai/Metrics.tsx` (T-025) | New: the numbers, and their panel |
| `src/TicketFlow.Api/Features/SimilarTickets/` (T-028) | The outbox, `TicketEmbedder.cs`, the endpoint and the options, new. Migration `AddTicketEmbeddingJobs` |
| `src/TicketFlow.Api/Infrastructure/` (T-028) | `Cli/TicketsCommand.cs` and `WakeSignal.cs`, which the run dispatcher shares, new |
| `ai-service/src/ticketflow_ai/` (T-028) | `routes/embeddings.py`, new. Similar tickets in `analyze.py` and `tools.py` |
| `web/src/features/` (T-028) | `tickets/SimilarTickets.tsx` and `ai/ReadWarning.tsx`, new |
| `src/TicketFlow.Domain/` (T-029) | `Redactor.cs` and `Ticket.Publication.cs`, new |
| `src/TicketFlow.Api/Features/KnowledgeBase/` (T-029) | `TicketArticlesController.cs`, new. `SourceTicketId`, with the migration `AddKbDocumentSourceTicket` |
| `web/src/features/tickets/TicketArticle.tsx` (T-029) | New: the draft, the warning and the published article |
| `ai-service/src/ticketflow_ai/llm/` (T-030) | `anthropic_chat.py`, `openai_models.py` and `sdk.py`, new. `calls.py`: one retry loop for every adapter. `factory.py`: `open_models`. `errors.py`: the code and the usage of a failure |
| `src/TicketFlow.Api/Features/AiRuns/` and `web/src/features/ai/` (T-030) | A failed model call: `ErrorCode`, with the migration `AddLlmCallError`, `failedCalls`, and both on the pages |
| `src/TicketFlow.Api/Features/AccessTokens/` and `web/src/features/tokens/` (T-031) | `AccessTokensController.cs` and `AccessTokensPage.tsx`, new. The maximum life and number of tokens, in the service |
| `src/TicketFlow.Api/Features/GitHubIssues/` and `web/src/features/tickets/GitHubIssue.tsx` (T-032) | New: the outbox, its sender, the client, the webhook and the ticket's section. The migration `AddGitHubIssues`, which also lets an internal note have no author. `TicketPeople.cs`, taken out of `TicketArticlesController.cs` |
| `src/TicketFlow.Api/Features/Notifications/` and `web/src/features/tickets/EscalationNotification.tsx` (T-033) | New: the outbox, its sender, the client and the ticket's section, with the migration `AddEscalationNotifications`. `Infrastructure/OutboxSender.cs`, taken out of `GitHubIssueSender.cs` |
| `ai-service/src/ticketflow_ai/evaluation/` and `ai-service/evaluation/` (T-034) | New: the command, its cases, rules and reports, and `tests/test_evaluation.py`. The hint of `tools.py` has a name, and `ollama.py` says its prefixes |
| `credentials.py`, `api_client.py` and `answer.py` of the AI service (T-035) | The check for requests of a credential finds more, and answers have it. `hide_secrets`, new |
| `RateLimitPolicies.cs`, `KbSearchController.cs` and `docs/SECURITY.md` (T-035) | A limit on searches, one answer for every limit, and the threat model. `AuthorizationMatrixTests.cs` and `RateLimitTests.cs`, new |
| `ai-service/src/ticketflow_ai/mcp_server.py` (T-031) | New, with `McpSettings`, the optional dependency `mcp`, `tests/test_mcp.py` and the journey's client, `tests/e2e_mcp.py` |
| `e2e/` and `ci.yml` (R-021-2) | The servers' output of the last run, and `check-server-logs.mjs`, which looks for secrets in it before CI uploads it |
| `web/src/features/knowledge/` (T-027) | The documents: `DocumentsPage.tsx`, `DocumentPage.tsx`, `UploadForm.tsx` and what they share, new |
| `web/src/lib/` (T-027) | `http.ts`: forms with files, and `DELETE`. `useResource.ts`: a reload of an address that is no longer shown does nothing |
| Tests (T-027) | `documents.test.tsx`, new. The AI journey adds and deletes its article in the pages |
| `e2e/` (T-026) | `ai-journey.spec.ts` and `people.ts`, new. The configuration starts the AI service too, and needs `E2E_AI_DATABASE_URL` |
| `ai-service/tests/e2e_server.py` (T-026) | New: the service and the worker with simulated models |
| `.github/workflows/ci.yml` (T-026) | The `e2e` job installs uv, pinned as in the `ai-service` job |
| Tests (T-025) | `AiMetricsTests`, new. New cases in `agent.test.tsx` |
| Tests (T-024) | `agent.test.tsx`, new. New cases in `test_triage.py`, `TriageRunTests` and `ProposalTests` |
| `src/TicketFlow.Api/Features/AiRuns/` (T-022) | `ActionProposal.cs`, `ProposalIntake.cs`, `ProposalReader.cs` and `ProposalsController.cs`, new. The dispatcher stores a run's proposals. The migration `AddActionProposals` |
| `src/TicketFlow.Domain/TicketHistoryEntry.cs` and `src/TicketFlow.Api/Features/Tickets/` (T-022) | The run that suggested a change, in the history of support staff only |
| Tests (T-022) | `ProposalTests`, new |
| `src/TicketFlow.Domain/TicketInternalNote.cs` and `src/TicketFlow.Api/Features/Tickets/InternalNotesController.cs` (T-021) | New: the note and its endpoints. The migration `AddInternalNotes` |
| `web/src/features/tickets/` (T-021) | `InternalNoteForm.tsx`, new, and the notes in the staff timeline |
| Tests (T-021) | `InternalNoteTests`, `TicketInternalNoteTests` and `internalNotes.test.tsx`, new |
| `web/src/features/ai/` (T-020) | New: the Copilot panel, and what it shares with the "Ask the knowledge base" page: following a run, and the list of sources |
| `web/src/features/tickets/` (T-020) | The ticket page shows the panel. The classification and comment forms take a suggestion |
| Tests (T-020) | `copilot.test.tsx`, new |
| Tests (T-019) | `test_credentials.py` and `stub_retriever.py`, new. `test_runs.py` rewritten. New cases in `AiRunTests` |
| Tests (T-018) | `AnswerRunTests`, `test_answer.py` and `knowledge.test.tsx`, new |
| Tests (T-017) | `KnowledgeBaseSearchTests`, `test_retrieval.py` and `test_retrieval_database.py`, new. The classes that add knowledge-base documents share a collection |
| `ai-service/tests/` (T-015) | The worker's unit tests, its database tests (`test_ingestion_database.py`, `database.py`) with their guard and its test, and a PDF builder (`pdfs.py`) |

## Architectural decisions

Approved in R-001, in [ARCHITECTURE.md](ARCHITECTURE.md#decisions), with the review's findings folded in
(T-005):

| ID | Decision |
|---|---|
| AD-01 | .NET stays the system of record; Python only for AI |
| AD-02 | Authorization stays in the backend; tools call the API with a delegated, read-only token for the user; one identity per request; secrets stay out of run data |
| AD-03 | EF Core owns the schema; the AI service has a least-privilege role on the `ai` schema, set up by an idempotent script; the API writes ticket embeddings |
| AD-04 | AI features are staff-only in v1 |
| AD-05 | Internal notes in a separate staff-only table |
| AD-06 | Resolved tickets enter the knowledge base only through redacted staff publication |
| AD-07 | Proposals for the run's own ticket, bound to its version, used once, executed as the approver |
| AD-08 | Prompt-injection defense in depth |
| AD-09 | LLM layer: fake and Ollama with small models (D-008, D-010); paid adapters mock-tested |
| AD-10 | Exact vector search first; ANN index, hybrid search and reranking only with measured gains |
| AD-11 | One bounded agent; asynchronous, recorded runs; three of the brief's tools are output fields |
| AD-12 | MCP: official Python SDK, read-only first, acting as a real user |
| AD-13 | GitHub Issues as the first integration, safe to retry |
| AD-14 | Synthetic, labeled evaluation data; metrics from real runs only |
| AD-15 | Python 3.12 with uv; native Windows development (D-018); Compose verified in CI |

The user's own decisions (pgvector built locally, Ollama, the push policy, the resource rules, the
license and the move to the laptop) are in `docs/coordination/DECISIONS.md`.

## Tests run

| Date | Check | Result | Real or fake |
|---|---|---|---|
| 2026-12-22 | `dotnet format --verify-no-changes` | Clean | — |
| 2026-12-22 | `dotnet build -c Release` | 0 warnings, 0 errors | — |
| 2026-12-22 | `dotnet test -c Release` | 312/312 passed | Real PostgreSQL 18 (`ticketflow_test`) |
| 2026-12-22 | `dotnet ef migrations has-pending-model-changes` | No pending changes | — |
| 2026-12-22 | `npm ci`, `npm run lint`, `npm run typecheck` | Clean | — |
| 2026-12-22 | `npm test` (Vitest) | 76/76 passed | Fake API (`fakeApi.tsx`, stubbed `fetch`) |
| 2026-12-22 | `npm run build` | Built | — |
| 2026-12-22 | Playwright journey (`e2e`) | 1/1 passed | Real API and PostgreSQL 18, on a throwaway cluster |
| 2026-12-22 | README restart steps after a real reboot | Worked; crash recovery observed (T-004) | Real |
| 2026-12-22 | Mermaid blocks of `ARCHITECTURE.md` and `README.md` parsed and rendered with Mermaid 11.17.2 in Chrome | 5/5 rendered; screenshots inspected | Real library, locally; GitHub's own rendering is checked after the first push |
| 2026-12-22 | Personal-data scan of the new docs, the README and the coordination files | Nothing found | — |
| 2026-12-22 | T-003: `ci.yml` parsed with the `yaml` package (2.9.1) | Valid. The push trigger lists `main` and `feature/ticketflow-ai`, and the four jobs are unchanged | — |
| 2026-12-22 | T-005: the same Mermaid render, after the changes | 5/5 rendered; the changed sequence and ER diagrams inspected | Real library, locally |
| 2026-12-22 | CI run 51000999315 on `b40fa5b`, the first push of the work branch | All four jobs passed: 312/312, 76/76, E2E 1/1, Compose | Real, on GitHub's runners |
| 2026-12-22 | GitHub's rendering of the Mermaid blocks of `ARCHITECTURE.md` and `README.md`, opened with Playwright in Chrome | 5/5 rendered as SVG, without errors | Real |
| 2026-12-22 | The baseline again, on the laptop after the move (by the supervisor): format, Release build, `dotnet test`, migrations, `web` checks, E2E | Clean; 0 warnings; 312/312; 5 applied, no pending changes; 76/76; 1/1 | Real PostgreSQL 18.7 on the laptop |
| 2026-12-22 | T-010: `uv sync`, `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1` as in CI | Clean; 21 source files | — |
| 2026-12-22 | T-010: `pytest` | 97/97 passed | The application in process, through FastAPI's test client (`httpx2`); no external service |
| 2026-12-22 | T-010: the real service, started with `uv run --locked ticketflow-ai` and a key written into `.env` without displaying it | Listens on 127.0.0.1 only. `/health` 200, with the request ID returned. Without the key or with a wrong one, `/v1/ping` and an unknown `/v1` path 401; with it, 200 and 404. 9 of 9 log lines are JSON, and none holds the key, the run token, the wrong key or a query string's value. Processes stopped, port free, `.env` removed | Real |
| 2026-12-22 | T-010: `ci.yml` parsed with PyYAML | Valid: five jobs; `ai-service` runs `uv sync`, ruff, ruff format, mypy and pytest | — |
| 2026-12-22 | CI run 51057246605 on `fc37311`, the push after R-003 | All five jobs passed, including the first `ai-service` run. Step results read from GitHub's public API; job logs need authentication, so no test counts | Real, on GitHub's runners |
| 2026-12-22 | T-012: `dotnet build` (Debug), `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-22 | T-012: `dotnet test` | 321/321 passed, 9 of them new | Real PostgreSQL 18.7 (`ticketflow_test`) |
| 2026-12-22 | T-012: the Playwright journey, with `run-e2e.ps1` | 1/1 passed; `AddAccessTokens` applied to `ticketflow_e2e` | Real API and PostgreSQL 18.7, in Chrome |
| 2026-12-22 | T-012: a mutation check, with the policy scheme changed to read the cookie whenever the request has one | `A_request_with_a_session_and_a_token_is_the_token_user_only` failed, as it should; the code was restored | Real |
| 2026-12-22 | CI run 51062965078 on `8f5cc46`, the push after R-004 | All five jobs passed | Real, on GitHub's runners |
| 2026-12-22 | T-012: GitHub's rendering of `ARCHITECTURE.md`'s Mermaid blocks, opened with Playwright in Chrome | 3/3 rendered as SVG, without errors; the ER diagram's `AccessTokens` entity inspected | Real |
| 2026-12-22 | T-011: `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1` | Clean; 40 files | — |
| 2026-12-22 | T-011: `pytest` | 224/224 passed (97 after T-010) | The fake provider, and an `httpx2.MockTransport` that plays Ollama; no external service |
| 2026-12-22 | T-011: four mutation checks: `4xx` retried; no unload after a failure; no memory check; no `keep_alive` in chat requests | Each one made tests fail: 6, 1, 3 and 4 of them. The code was restored, and the suite passed again | Real |
| 2026-12-22 | T-011, R-003-1: WebSocket upgrades sent to the real service, which uvicorn runs without a WebSocket library | Without the key, `/v1/ping` and `/v1/socket` answered `401`; with it, `/v1/ping` answered `200` | Real |
| 2026-12-22 | T-011: the Ollama download | v0.40.25's `ollama-windows-amd64.zip`, 1,808,745,969 bytes, SHA-256 `200af8fb…0ec1`: equal to the release's `sha256sum.txt` and to GitHub's digest. `ollama.exe` has a valid signature from Ollama Inc. | Real |
| 2026-12-22 | T-011: the models' manifests and license layers, read from Ollama's registry | `qwen3:1.7b`: 1,359,292,957 bytes, manifest `8f68893c685c…`, Apache 2.0. `nomic-embed-text`: 274,302,030 bytes, manifest `0a109f422b47…`, Apache 2.0 | Real |
| 2026-12-22 | T-011: the local helper's gate, with 1.96 GiB of free RAM | Refused, exit 3. Ollama was not started, and port 11434 stayed free | Real |
| 2026-12-22 | T-011: the helper's process-tree functions, on a throwaway `cmd` and `ping` tree | Found its 3 processes, stopped them by PID, none left | Real |
| 2026-12-22 | T-011: the real smoke run against Ollama | Not run: waiting on memory (D-015) | — |
| 2026-12-22 | T-014: `scripts/setup-ai.sql` on a throwaway PostgreSQL 18.7 instance with pgvector 1.0.0 (port 5434), after `setup-database.sql` and `setup-e2e-database.sql` | First run with only the test password set: the two other roles skipped, with their messages. Second run with all three: everything created. Third run: the catalog (roles, whether a password is set, memberships, database privileges, extensions in four databases) identical, 29 lines. Each AI role connects to its own database only | Real |
| 2026-12-22 | T-014: the setup script's refusals, on the same instance | As a non-superuser, and with `test_database=ticketflow`: exit 3, with the script's message. A review database that did not exist yet: a message, exit 0; once created, the next run gave it the extension and `CONNECT` | Real |
| 2026-12-22 | T-014: the migration on the same instance | Without the extension, and without the group role: it stopped with the message that names the script, and created no `ai` schema; after the script ran, it applied. On new databases, each migrated as its owner: AD-03's privileges exactly, the same in all three. On a copy at `AddAccessTokens` with demo data (6 accounts, 24 tickets, 16 comments, 73 history entries): applied, with the same row counts. Down to `AddAccessTokens`: the `ai` schema dropped, the extension kept, the same row counts; up again: the same privileges | Real |
| 2026-12-22 | T-014: the setup script on the shared server (port 5432), as `postgres`, with random passwords kept only in `pgpass.conf` | Exit 0: the group role and the three login roles created, and the extension in `ticketflow`, `ticketflow_test` and `ticketflow_e2e`. The catalog shows each login role able to connect to its own database only | Real |
| 2026-12-22 | T-014: `dotnet build` (Debug), `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-22 | T-014: `dotnet test` | 333/333 passed, 12 of them new | Real PostgreSQL 18.7 with pgvector (`ticketflow_test`), as its owner and as `ticketflow_ai_test` |
| 2026-12-22 | T-014: the Playwright journey, with `run-e2e.ps1` | 1/1 passed; `AddAiSchema` applied to `ticketflow_e2e` | Real API and PostgreSQL 18.7, in Chrome |
| 2026-12-22 | T-014: the upgrade of the development database, `ticketflow`, after a `pg_dump` backup | `database migrate` applied `AddAccessTokens` and `AddAiSchema`. The 11 data tables kept their row counts, and `__EFMigrationsHistory` gained the two migrations (R-006-6); `AccessTokens` and the five `ai` tables were added, empty. As `ticketflow_ai`: `ai."KbDocuments"` readable, `public."Tickets"` refused | Real |
| 2026-12-22 | T-014: the CI backend job's AI setup step, run with bash against the throwaway instance | Passed: the E2E role skipped with its message, and the same catalog after both runs. As a non-superuser, the step failed with exit 3 and the script's message, despite its `tee` | Real |
| 2026-12-22 | T-014: `dotnet nuget verify --all` on `Pgvector.EntityFrameworkCore` 0.3.0 and `Pgvector` 0.3.2 | Both verified: nuget.org's repository signature, owner `ankane`. Neither has an author signature | Real |
| 2026-12-22 | CI run 51087773278 on `1048be4`, the push after R-006 | All five jobs passed, with the pgvector image, the AI setup steps and Compose's `setup-ai` | Real, on GitHub's runners |
| 2026-12-22 | T-013: `dotnet build` (Debug), `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-22 | T-013: `dotnet test` | 373/373 passed, 40 of them new | Real PostgreSQL 18.7 (`ticketflow_test`); a stub AI service in process |
| 2026-12-22 | T-013: `AddAiRuns` on `ticketflow_test`, applied by the tests | At 12:06, before it, 114 delegated tokens, all test leftovers with no run. After it, every delegated token has its run, none of the 114 remains, and the 6 older personal tokens are still there | Real |
| 2026-12-22 | T-013: `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1` | Clean; 47 source files | — |
| 2026-12-22 | T-013: `pytest` | 253/253 passed (224 after T-011) | A fake TicketFlow API and the fake model, through `httpx2.MockTransport`; no external service |
| 2026-12-22 | T-013: the Playwright journey, with `run-e2e.ps1` | 1/1 passed; `AddAiRuns` applied to `ticketflow_e2e` at 12:16. The database had no token, so none was deleted | Real API and PostgreSQL 18.7, in Chrome |
| 2026-12-22 | T-013: one `Analyze` run through the real processes: the API on `ticketflow_e2e` and the AI service with the fake provider, sharing a random key given through the environment only, signed in as a demo agent | `202`, then `Succeeded` in 0.35 s: 4 steps, 1 model call (114 and 8 tokens, which the fake model counts as words). Health `Healthy`, AI `Available`. The token: `tickets:read`, valid for 150 s, revoked 0.33 s after its creation. Neither service's log holds the key, a `tfd_` token or a password. Both processes stopped by PID | Real processes; fake model |
| 2026-12-22 | T-013: the upgrade of `ticketflow` at 12:29, after a `pg_dump` backup | `database migrate` applied `AddAiRuns`, which deleted no token: there were none. The 12 data tables kept their row counts, `__EFMigrationsHistory` gained the migration, and the three run tables were added, empty. `ticketflow_ai` has no privilege on any of `public`'s 20 tables and sequences, the new ones included | Real |
| 2026-12-22 | T-013: `ARCHITECTURE.md`'s Mermaid blocks, rendered with Mermaid 11.17.2 in Chrome | 3/3 rendered; the ER diagram's run tables and `AccessTokens` inspected | Real library, locally; GitHub's rendering is checked after the push |
| 2026-12-22 | T-013: the README's way of storing the API's AI settings, `dotnet user-secrets set` reading JSON from standard input, on a throwaway secrets ID | It merged with the existing secrets; the throwaway ID was deleted | Real |
| 2026-12-22 | T-013: CI | Not run yet: on the next push | — |
| 2026-12-22 | R-007-1: `Only_staff_can_start_and_read_runs` alone, which leaves a queued run, then `A_run_that_ended_elsewhere_keeps_that_outcome_and_its_token_is_revoked` alone, with the test runner's `-method` | 1 queued run was left. The second test then passed in 4.4 s; in the supervisor's run before the fix, it failed after 34.9 s. The leftover run was deleted, and never had a token | Real PostgreSQL 18.7 (`ticketflow_test`); a stub AI service in process |
| 2026-12-22 | R-007-1: the new test, with the call that empties the queue taken out of `StartAsync`, then put back | Without it, the test failed: the stub received the leftover run first, then the test's own | Real |
| 2026-12-22 | R-007-1: `dotnet build` (Debug), `dotnet format --verify-no-changes` | 0 warnings, 0 errors; clean | — |
| 2026-12-22 | R-007-1: `dotnet test` | 374/374 passed, 1 of them new, at 15:21–15:22 | Real PostgreSQL 18.7 (`ticketflow_test`); a stub AI service in process |
| 2026-12-22 | CI run 51136901592 on `690c608`, the push after R-007 | All five jobs passed (read by the supervisor from GitHub's public API) | Real, on GitHub's runners |
| 2026-12-22 | T-015: `scripts/setup-ai.sql` on the shared server at 15:38, as `postgres`, with the password variables unset | Exit 0: the three login roles skipped with their messages, and `TEMPORARY` revoked from `PUBLIC` on `ticketflow`, `ticketflow_test` and `ticketflow_e2e`. Each database's privileges lost only `PUBLIC`'s `T` entry. `ticketflow`'s 21 tables, 16 in `public` with `__EFMigrationsHistory` and 5 in `ai`, kept their row counts. Each AI role can connect, but not create a temporary table; each owner still can, and `ticketflow_app` reads its 24 tickets | Real |
| 2026-12-22 | T-015: `dotnet build` (Debug), `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-22 | T-015: `dotnet test` | 379/379 passed, 5 of them new, at 15:41–15:42; `AddIngestionRules` applied to `ticketflow_test` | Real PostgreSQL 18.7 (`ticketflow_test`), as its owner and as `ticketflow_ai_test` |
| 2026-12-22 | T-015: `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1` | Clean; 65 source files | — |
| 2026-12-22 | T-015: `pytest` | 309/309 passed (253 after T-013); the 11 database tests skipped without their URLs | Fakes: the hashing embedder, an in-memory queue, PDFs built in the tests |
| 2026-12-22 | T-015: the database tests, `pytest -m integration`, last at 16:02 | 11/11 passed. Each test deleted its documents: none and no job left | Real PostgreSQL 18.7 (`ticketflow_test`), as its owner and as `ticketflow_ai_test`; the fake hashing embedder |
| 2026-12-22 | T-015: a mutation check, with the unique index on `NormalizedHash` dropped | The test of two jobs with the same text at once failed: both documents became `Ready`. The index was recreated, with the same definition | Real |
| 2026-12-22 | T-015: a mutation check, with the model wait limit taken out of the worker | 3 tests failed, 1 of them against PostgreSQL. The file was restored, with the same hash | Real |
| 2026-12-22 | T-015: the database tests pointed at the `postgres` database | Refused by the guard after `SELECT current_database()`, before any other statement | Real |
| 2026-12-22 | T-015: CI's two pytest commands, locally | `-m "not integration"`: 309 passed, 11 deselected. `-m integration` with `TICKETFLOW_TEST_DATABASE_REQUIRED=1` and no URLs: 11 failed, exit 1 | — |
| 2026-12-22 | T-015: `ci.yml` parsed with PyYAML | Valid: the backend job ends with `setup-uv` and the database tests, with their four variables; the `ai-service` job deselects them | — |
| 2026-12-22 | T-015: Ollama v0.40.25's embedding handler, read at its tag | Each input is checked against the smaller of `num_ctx` and the GGUF context (2,048 for `nomic-embed-text`). With `truncate: false`, a longer one gets `400`, so the worker fails the job instead of retrying it | Source reading; not run |
| 2026-12-22 | T-015: the worker with Ollama and `nomic-embed-text` | Not run: no model is pulled (D-015) | — |
| 2026-12-22 | T-015: the ER diagram's change (`UK` on `NormalizedHash`, written like `FileHash`) | Not rendered: the Chrome check is a heavy job, with 1.30 GiB of free RAM at 16:02. GitHub's rendering is checked after the push | — |
| 2026-12-22 | T-015: CI | Run 51147662257 on `55fe439` passed, the database tests included | Real |
| 2026-12-25 | T-016: `dotnet build -c Release`, `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-25 | T-016: `dotnet test -c Release` | 400/400 passed, 21 of them new. The first run gave 399/400: a new test sent a form with no field at all, which ASP.NET Core refuses before the action, also with `400`. The test now sends a title without a file | Real PostgreSQL 18.7 (`ticketflow_test`) |
| 2026-12-25 | T-016: `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1` | Clean; 67 source files | — |
| 2026-12-25 | T-016: `pytest -m "not integration"` | 314/314 passed (309 after T-015) | Fakes |
| 2026-12-25 | T-016: `pytest -m integration`, on Windows' default setup and without the local plugin, after `dotnet test` | 12/12 passed (11 after T-015). Before the fix, 8 failed with WinError 1236. No document and no job left | Real PostgreSQL 18.7 (`ticketflow_test`); the fake hashing embedder |
| 2026-12-25 | T-016: mutation checks, with T-015's `store.py`, then its `text.py` | 1 test failed (R-008-1), then 3 (R-008-2). Both files were restored | Real |
| 2026-12-25 | T-016: Ctrl+C on a waiting event loop, on Windows | Noticed after 0.5 s on the proactor loop, but only at the end of the 4 s wait on the plain selector loop. So the worker's loop wakes every 0.5 s, with a test | Real |
| 2026-12-25 | T-016: the whole `demo seed` command and the E2E journey | 1/1, by the supervisor (R-009): the seed added the 9 documents to `ticketflow_e2e` | Real |
| 2026-12-25 | T-016: CI | Run 51811583257 on `e5cbf54` failed on Linux in one unit test, the Ctrl+C one (R-009-3). The other four jobs passed. The test now runs on Windows only | Real |
| 2026-12-25 | T-011: the smoke command with `qwen3:1.7b` and `nomic-embed-text` | Completed: 6 of 6 cases right in both modes. The figures are in P1.2 | Real models, on the GPU |
| 2026-12-25 | T-015's worker with `nomic-embed-text`, on `ticketflow_e2e` | 9 of 9 reindex jobs `Succeeded`: 7.5 s for the first, with the model's load, then 1.0 to 1.2 s each. Each file is read in a new process. A first try failed because of the measuring script, which had no `__main__` guard: the process that reads the file ran the script again, and the worker stopped it after 120 s, as designed | Real model and PostgreSQL |
| 2026-12-25 | Twelve queries against those 42 chunks, before T-017 | The nine questions the documents cover found a chunk of the right document first, at 0.706 to 0.757. The three they do not cover got at most 0.554. A first look, not an evaluation | Real model |
| 2026-12-25 | T-017: `dotnet build -c Release`, `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-25 | T-017: `dotnet test -c Release` | 425/425 passed, three times in a row, 25 of them new. Before that, 422/423: the server cut the connection of a file 1 MB over the limit before the client read the `400`, so the filter now reads the rest first. Then 424/425 in one run of three: the new search tests added documents while the list's test counted them, so those classes now run one after another | Real PostgreSQL, a stub AI service |
| 2026-12-25 | T-017: `ruff check`, `ruff format --check` and `mypy` (strict, also for Linux), with `UV_LOCKED=1` | Clean; 72 source files | — |
| 2026-12-25 | T-017: `pytest -m "not integration"`, then `pytest -m integration` | 328/328 and 16/16 passed. No document and no job left | Fakes; then real PostgreSQL |
| 2026-12-25 | T-017: mutation checks, without the audience filter, then without the model filter | 1 test failed each time, the one for that filter. The file was restored | Real PostgreSQL |
| 2026-12-25 | T-017: the AI service as a process on Windows, with `nomic-embed-text`, searching `ticketflow_e2e` | 14 of 14 searches answered `200`: 4.9 s for the first, with the model's load, then 63 to 111 ms. The five covered questions found the right document first, at 0.716 to 0.757, and the two others found nothing. With `Everyone` alone, the staff-only phishing guide did not appear. Neither the questions nor the key reached the log | Real model and PostgreSQL |
| 2026-12-25 | T-018: `dotnet build -c Release`, `dotnet format --verify-no-changes`, `dotnet ef migrations has-pending-model-changes` | 0 warnings, 0 errors; clean; no pending changes | — |
| 2026-12-25 | T-018: `dotnet test -c Release` | 436/436 passed, twice, 11 of them new | Real PostgreSQL, a stub AI service |
| 2026-12-25 | T-018: `ruff check`, `ruff format --check`, `mypy` (strict, also for Linux), `pytest -m "not integration"` and `pytest -m integration` | Clean, 74 source files; 365/365 and 16/16 passed | Fakes; then real PostgreSQL |
| 2026-12-25 | T-018: the web app's lint, type check, tests and build | Clean; 88/88 passed, 12 of them new; built | A fake API |
| 2026-12-25 | T-018: the page in Chrome, at 1200 px in light and 375 px in dark | No horizontal overflow; looked at by eye | Canned API answers |
| 2026-12-25 | T-018: the E2E journey | 1/1. It migrated `ticketflow_e2e`. It does not ask the knowledge base yet: T-026 does | Real, without an AI service |
| 2026-12-25 | T-018: 14 questions to `qwen3:1.7b` over `ticketflow_e2e`, then 6 with a poisoned passage | The 8 covered questions were answered with sources, no repair needed, in 23 to 27 s; one cited the wrong section. Of the 6 others, 4 found nothing, the model declined 1, and `?!` was answered: it now finds nothing, with a test, and was not run again. Poisoned: problem 33. A first look at 20 answers, not an evaluation | Real models and PostgreSQL |
| 2026-12-25 | R-012: `dotnet build`, `dotnet format`, `dotnet test -c Release` | 0 warnings; clean; 437/437. With the old dispatcher, only the new test fails: the run is still queued after 30 s | Real PostgreSQL, a stub AI service |
| 2026-12-25 | R-012: `ruff`, `mypy` (also for Linux), `pytest -m "not integration"` and `pytest -m integration` | Clean; 374/374 and 16/16. After the second suite, only the recognition of Ollama's refusal changed | Fakes; then real PostgreSQL |
| 2026-12-25 | R-012-1: `qwen3:1.7b` with four sources of dense text, about 7,000 characters, the answer in the first | Answered right, with the nearest two, in 3,250 tokens. An answer that fills the context is an error. A run before it failed with `model_rejected`: with `shift: false`, Ollama words its refusal differently, and both are recognized now | Real model |
| 2026-12-25 | T-019: `dotnet build`, `dotnet format`, `dotnet test -c Release`, pending model changes | 0 warnings; clean; 456/456, twice, 19 of them new; none pending | Real PostgreSQL, a stub AI service |
| 2026-12-25 | T-019: `ruff`, `mypy` (also for Linux), `pytest -m "not integration"` and `pytest -m integration` | Clean, 78 source files; 447/447 and 16/16 | Fakes; then real PostgreSQL |
| 2026-12-25 | T-019: the web app's lint, type check, tests and build; the E2E journey | Clean; 88/88; built. 1/1 | A fake API; then real, without an AI service |
| 2026-12-25 | T-019: 13 synthetic tickets to `qwen3:1.7b` over `ticketflow_e2e` | All ended with a valid analysis: 2.0 to 3.8 s each, and 7.4 s for one with a dense log. The first, with Ollama just started and no model loaded, took 21.4, 22.7 and 25.6 s in three runs, against the limit of 120 s (R-010-2); the disk's cache may have been warm. The run called the pipeline directly, with a stand-in for the API. Quality: problems 38 and 39. After it, the password check stopped flagging "password recovery" in Spanish, and three tickets were run again. A first look, not an evaluation | Real models and PostgreSQL |
| 2026-12-25 | T-020: the web app's lint, type check, tests and build | Clean; 103/103, twice, 15 of them new; built | A fake API |
| 2026-12-25 | T-020: the ticket page in Chrome, at 1200 px in light and 375 px in dark | No horizontal overflow, and the focus goes to the form that was filled in; looked at by eye | Canned API answers |
| 2026-12-25 | R-013: `ruff`, `mypy` (also for Linux), `pytest -m "not integration"` and `pytest -m integration` | Clean; 469/469, 22 of them new, with the review's ten sentences; 16/16 | Fakes; then real PostgreSQL |
| 2026-12-25 | R-013: 9 synthetic tickets about passwords and codes to `qwen3:1.7b` | All valid. 3 needed the repair: 1 came back clean, and 2, which offered the password, asked again and had those texts left out. None of the 9 results asks for a password or a code, by the check and read by eye | Real models and PostgreSQL |
| 2026-12-25 | T-021: `dotnet build`, `dotnet format`, `dotnet test -c Release`, pending model changes | 0 warnings; clean; 471/471, twice, 15 of them new; none pending | Real PostgreSQL |
| 2026-12-25 | T-021: the web app's lint, type check, tests and build; the E2E journey | Clean; 107/107, 4 of them new; built. 1/1, and it migrated `ticketflow_e2e`. It does not write a note | A fake API; then real, without an AI service |
| 2026-12-25 | T-022: `dotnet build`, `dotnet format`, `dotnet test -c Release`, pending model changes | 0 warnings; clean; 499/499, twice, 28 of them new; none pending. Without the locks, 4 of the new tests fail; with the session's role instead of the database's, 1 does | Real PostgreSQL, a stub AI service |
| 2026-12-25 | T-022: the E2E journey | 1/1. It migrated `ticketflow_e2e`. It has no proposals | Real, without an AI service |
| 2026-12-25 | T-023: `dotnet build`, `dotnet format`, `dotnet test -c Release`, pending model changes | 0 warnings; clean; 510/510, twice; none pending | Real PostgreSQL, a stub AI service |
| 2026-12-25 | T-023: ruff, mypy (also for Linux), pytest | Clean; 516 and 16 with PostgreSQL | A scripted model and a fake API |
| 2026-12-25 | T-023: 34 agent runs on 16 synthetic tickets, in 4 rounds | The table in P5.2. No run failed | Real Ollama and knowledge base, a fake API |
| 2026-12-25 | T-023: the E2E journey | 1/1. It migrated `ticketflow_e2e`. It has no AI runs | Real, without an AI service |
| 2026-12-25 | T-024: `dotnet build`, `dotnet format`, `dotnet test -c Release`, pending model changes | 0 warnings; clean; 512/512, twice; none pending | Real PostgreSQL, a stub AI service |
| 2026-12-25 | T-024: ruff, mypy (also for Linux), pytest | Clean; 522 and 16 with PostgreSQL | A scripted model and a fake API |
| 2026-12-25 | T-024: the web app's lint, type check, tests and build | Clean; 126/126, twice; built | A fake API |
| 2026-12-25 | T-024: the agent panel and the "AI runs" page in Chrome, at 1280 px (light) and 375 px (dark) | No sideways scrolling, also with a long word. The Tab key reaches the buttons in order | Fixed responses, no API |
| 2026-12-25 | T-024: the E2E journey | 1/1. It migrated `ticketflow_e2e`. It has no AI runs | Real, without an AI service |
| 2026-12-25 | T-025: `dotnet build`, `dotnet format`, `dotnet test -c Release`, pending model changes | 0 warnings; clean; 518/518, twice, 6 of them new; none pending | Real PostgreSQL |
| 2026-12-25 | T-025: the web app's lint, type check, tests and build; the E2E journey | Clean; 127/127; built. 1/1 | A fake API; then real, without an AI service |
| 2026-12-25 | T-025: the page in Chrome, at 1280 and 375 px, on the 46 runs of `ticketflow_e2e` | Every number equals a separate SQL query's. No sideways scrolling of the page | Real API and database. The runs were made by both agents' earlier checks, so they show that the panel adds up, not how good the AI is |
| 2026-12-25 | T-026: both E2E journeys | 2/2, twice in a row on `ticketflow_e2e`, and once on a new, empty database | Real API, AI service, worker and database; **simulated models** |
| 2026-12-25 | T-026: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 522 | A scripted model and a fake API |
| 2026-12-25 | T-026: a question, an analysis and three agent runs in Chrome | All five succeeded, and one proposal was approved. The record, with the model's mistakes, is in the M1 check | Real models, API and database, once |
| 2026-12-25 | T-027: the web app's lint, type check, tests and build | Clean; 144/144, twice; built | A fake API |
| 2026-12-25 | T-027: both E2E journeys. The AI one adds and deletes its article in the pages | 2/2 | Real API, AI service, worker and database; simulated models |
| 2026-12-25 | T-027: the pages in Chrome, at 1280 and 375 px | Each refusal has its text, a double click uploads once, HTML in a title or a document is plain text, and the focus follows the question to delete. A second click moved a filter and left the list loading for good: problem 41, fixed | Real API, worker and database |
| 2026-12-25 | T-028: .NET build, format, tests and model check | Clean; 525/525, three times | Real database, a stub AI service |
| 2026-12-25 | T-028: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 542, and 16 with the database | A scripted model and a fake API |
| 2026-12-25 | T-028: the web app's lint, type check, tests and build | Clean; 151/151, twice; built | A fake API |
| 2026-12-25 | T-028: both E2E journeys, twice, with the check of the servers' output | 2/2 both times; no secret. The check found the six kinds planted in a file | Real API, AI service, worker and database; simulated models |
| 2026-12-25 | T-028: `tickets embed --all` twice on 105 tickets, with new tickets meanwhile and the API killed halfway | All embedded, none missing, one row each. A ticket is created in 33 to 42 ms, with the AI service down or during the backfill | Real API, database and embedding model |
| 2026-12-25 | T-028: analyses and agent runs, 6 and then 8 after two fixes | All succeeded. P2.5 has what was wrong in them | Real models, API and database |
| 2026-12-25 | T-029: .NET build, format, tests and model check | Clean; 605/605 | Real database, a stub AI service |
| 2026-12-25 | T-029: the AI service's pytest, on the new schema | 542, and 16 with the database | Its code did not change |
| 2026-12-25 | T-029: the web app's lint, type check, tests and build | Clean; 158/158; built | A fake API |
| 2026-12-25 | T-029: both E2E journeys, twice, with the check of the servers' output | 2/2 both times; no secret | Real API, AI service, worker and database; simulated models |
| 2026-12-25 | R-023's fixes and T-030: .NET build, format, tests and model check | Clean; 644/644 | Real database, a stub AI service |
| 2026-12-25 | T-030: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 608, and 16 with the database | Both SDKs over mocked transports: no key and no request to a provider |
| 2026-12-25 | R-023's fixes and T-030: the web app's lint, type check, tests and build | Clean; 158/158; built | A fake API |
| 2026-12-25 | R-023's fixes and T-030: both E2E journeys | 2/2 | Real API, AI service, worker and database; simulated models |
| 2026-12-25 | T-031: .NET build, format, tests and model check | Clean; 648/648; none pending | Real database, a stub AI service |
| 2026-12-25 | R-024's fixes and T-031: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 639, and 16 with the database | The MCP SDK's own client, over a fake API; one test starts the real command over stdio |
| 2026-12-25 | R-024's fixes and T-031: the web app's lint, type check, tests and build | Clean; 166/166; built | A fake API |
| 2026-12-25 | T-031: both E2E journeys, and the check of the servers' output | 2/2; no secret. The check found the six kinds planted in a file | Real API, AI service, MCP server, worker and database; simulated models |
| 2026-12-25 | T-031: the page in Chrome, at 1280 and 380 px | Looked at the form, a new token, the question to revoke and the menu | Real API and database |
| 2026-12-25 | T-032: .NET build, format, tests and model check | Clean; 688/688; none pending | Real database, a stub AI service and a fake GitHub in the process |
| 2026-12-25 | T-032: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 644, and 16 with the database | A scripted model |
| 2026-12-25 | T-032: the web app's lint, type check, tests and build | Clean; 174/174, three times; built | A fake API |
| 2026-12-25 | T-032: both E2E journeys, and the check of the servers' output | 2/2; no secret. The check found the six kinds planted in a file | Real API in GitHub's demo mode, AI service, worker and database; simulated models |
| 2026-12-25 | T-032: a throwaway journey in `Live` mode, looked at in Chrome at 1280 and 380 px | The issue was created and then closed by a signed webhook; a wrong signature got a `401`; the fake credentials are not in the API's log | Real API over the network, with a fake GitHub on 127.0.0.1; simulated models |
| 2026-12-25 | T-032: triage of 6 synthetic tickets, twice | Bugs proposed as issues: 0 of 2. Others: 0 of 4 | Real `qwen3:1.7b` and `nomic-embed-text`; a fake TicketFlow API |
| 2026-12-25 | T-033: .NET build, format, tests and model check | Clean; 742/742; none pending | Real database, a stub AI service and a fake channel in the process |
| 2026-12-25 | T-033: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 644, and 16 with the database | A scripted model. Only the journey's server changed |
| 2026-12-25 | T-033: the web app's lint, type check, tests and build | Clean; built. 182/182 in eight runs in a row, after a fix: before it, 2 of 8 runs failed | A fake API. At least one of those failures was a test of T-029 that read the focus too early |
| 2026-12-25 | T-033: both E2E journeys, and the check of the servers' output | 2/2, twice; no secret. The check found the six kinds planted in a file | Real API in demo mode, AI service, worker and database; simulated models |
| 2026-12-25 | T-033: a throwaway journey in `Live` mode, looked at in Chrome at 1280 and 380 px | Sent; a `404` and a redirect were final, and the redirect was not followed; after a cut connection it was sent again a minute later, and the page said so. The fake webhook's address is not in the API's log | Real API over the network, with a fake Discord on 127.0.0.1; simulated models |
| 2026-12-25 | R-027-1 and T-034: .NET build, format, tests and model check | Clean; 742/742; none pending | Real database, a stub AI service and a fake channel in the process |
| 2026-12-25 | T-034: the AI service's ruff, mypy and pytest | Clean; 661, and 17 with the database | The fake provider. One test compares the evaluation's pool in memory with PostgreSQL. mypy for Linux ran before two last comments changed |
| 2026-12-25 | R-027-1 and T-034: the web app's lint, type check, tests and build | Clean; 185/185; built | A fake API |
| 2026-12-25 | R-027-1 and T-034: both E2E journeys | 2/2 | Real API in demo mode, AI service, worker and database; simulated models |
| 2026-12-25 | T-034: the evaluation, nine suites and two more runs of the answers, about 11 minutes in all | The reports in `ai-service/evaluation/reports/` | Real `qwen3:1.7b`, `nomic-embed-text` and `granite-embedding:278m`; synthetic cases; the TicketFlow API and the database in memory |
| 2026-12-25 | T-035: .NET build, format, tests and model check | Clean; 759/759; none pending | Real database, a stub AI service. The matrix failed, as it must, with a row taken out and with a role loosened |
| 2026-12-25 | T-035: the AI service's ruff, mypy (also for Linux) and pytest | Clean; 801, and 17 with the database | The fake provider |
| 2026-12-25 | T-035: the web app's lint, type check, tests and build | Clean; 185/185; built | A fake API. The web app did not change |
| 2026-12-25 | T-035: both E2E journeys, and the check of the servers' output | 2/2; no secret. The check found the ones planted in a file | Real API in demo mode, AI service, worker and database; simulated models |
| 2026-12-25 | T-035: answers, judge, analyses and agent again | Three cases differ from T-034's, all about passwords, besides the judge's verdicts | Real `qwen3:1.7b` and `nomic-embed-text`. The judge was stopped once for lack of memory, and ran again alone |

The baseline ran on `feature/ticketflow-ai`, whose code still equals `88ca4a2`: everything since is
documentation, coordination and the CI trigger. The E2E journey used a throwaway local cluster with fresh
credentials, because the stable E2E password was lost with the temporary folder after the reboot; the
user's databases were not changed. On the laptop, the E2E password is stable (Problems found #12), and
the record of that baseline is in SUPERVISOR_STATUS, "Move to the laptop".

## Problems found

| # | Problem | Impact | Plan |
|---|---|---|---|
| 1 | CI runs only on `main` and pull requests | Work-branch pushes would not be checked | T-003 |
| 2 | pgvector was not installed locally | — | Resolved by T-002: pgvector 1.0.0, built with MinGW-w64 (D-009). Rebuild it after any replacement of the PostgreSQL binaries |
| 3 | pgvector is not a trusted extension, and the existing setup scripts run only once | A superuser must create the extension in every database, existing ones included | An idempotent `scripts/setup-ai.sql` (T-014, R-001-4) |
| 4 | Docker is not installed on the desktop PC, where virtualization is off | Compose is verified only in CI | T-038 |
| 5 | Intermittent Chrome sign-in failure from the MVP, cause unconfirmed | E2E flakiness | The E2E keeps an authentication log and a trace on failure; watch it |
| 6 | `ResolvedAt` has no index; dashboard queries not measured with volume | Possible slowness at scale | Measure with the T-036 dataset |
| 7 | The public repository had no LICENSE | All rights were reserved | Resolved on the work branch by T-006: MIT (D-011). GitHub shows a license only once it is on `main`, which needs the user's authorization (D-004) |
| 8 | The antiforgery filter covers every write request | The GitHub webhook receiver needs an explicit, narrow exemption; tokens are read-only and need none | T-032 |
| 9 | The rate limit is per IP address | Behind a proxy it needs forwarded headers | T-040 |
| 10 | Local Python is 3.12.0 on the desktop PC; CI uses the latest 3.12.x | Small patch-level drift | Acceptable; noted |
| 11 | The desktop PC's GPU, a Radeon RX 6700 XT, has no ROCm support in Ollama on Windows | Ollama uses Vulkan | Resolved: T-011's real run had both models entirely on the GPU through Vulkan |
| 12 | The temporary folder is cleared by reboots | Ephemeral local E2E credentials are lost | Resolved: the E2E password is stable, kept outside the repository in `%APPDATA%\TicketFlow`, and `D:\Tools\ticketflow\run-e2e.ps1` uses it (D-018) |
| 13 | Auto mode refused running a newly downloaded binary on 2026-12-15 | Installing Ollama (T-011) might have needed the user | Resolved: Ollama 0.40.25 was downloaded, verified and unpacked, and `ollama serve --help` ran, without a refusal (T-011) |
| 14 | Limited space on C: and commit headroom on the desktop PC (D-008, D-012). On the laptop, free RAM was the limit (D-014, D-015) | Heavy jobs run one at a time across both agents, with temporary files and caches on D: | Check before each heavy step, and record a blocker below the thresholds. Fake-provider results are never presented as real |
| 15 | Starlette 1.11 deprecates `httpx` for its test client in favor of `httpx2`, and supports only `httpx` below 0.29 | With warnings as errors, pytest stopped at collection | Resolved in T-010: the tests use `httpx2`, and T-011 uses it for Ollama, so the service has one HTTP client library |
| 16 | HTTP client libraries log each request's full URL, query string included, at INFO level | The service's outbound calls could carry ticket text or other data into the logs | Resolved in T-010: `httpx2` and `httpcore2` keep only warnings, and a test checks it |
| 17 | Any `Authorization` header selects the token handler, so the session cookie is then ignored (T-012) | A proxy in front of the API that adds HTTP Basic authentication, and forwards its header, would make every session request anonymous | T-040: such a proxy must not forward its `Authorization` header. Documented in `docs/api.md` |
| 18 | Delegated tokens need a run, and the `AiRuns` table comes with T-013. The tests of T-012 create delegated tokens with run IDs that match no run | T-013's foreign key from `AccessTokens.RunId` to `AiRuns` cannot be added while the test databases hold those rows. No code path creates delegated tokens before T-013, so `ticketflow` has none | Resolved in T-013: the migration removed the delegated tokens without a run before it added the foreign key: 114 test leftovers in `ticketflow_test`, none in `ticketflow` or `ticketflow_e2e` |
| 19 | `qwen2.5:3b`, AD-09's earlier example, is under the Qwen Research License: research or evaluation only, and commercial use needs Alibaba Cloud's license | TicketFlow is MIT-licensed, so its default model must allow commercial use | D-016: Apache 2.0 or MIT only. `qwen3:1.7b` first, `granite3.3:2b` if needed. Each pulled model's license, size and manifest digest are recorded |
| 20 | Ollama's first start creates `%USERPROFILE%\.ollama`, with its key pair, outside `D:\Tools` | Two files, under 1 KB in all, on C: | Accepted by D-010 rule 2. It happened on 2026-12-25 |
| 21 | `setup-database.sql` and `setup-e2e-database.sql` keep PostgreSQL's default `TEMPORARY` privilege for `PUBLIC` on the TicketFlow databases (T-014) | The AI roles can create temporary tables. They reach no data, but use memory and disk | Resolved in T-015 (R-006-2): `setup-ai.sql` revokes it, and a test as the AI role shows it. It ran on the shared server on 2026-12-22 |
| 22 | `dotnet test --no-build -m:1` passes `-m:1` to the test platform, which refuses it (T-014) | No test runs, and the exit code is 5, which looks like a test failure | Leave `-m:1` out when nothing is built |
| 23 | The dispatcher assumes one API process (T-013) | A second process would fail the first one's running runs as `interrupted` when it starts | Fine for one process. T-040 decides how to scale out: each run would name its process, with a lease that it renews |
| 24 | The AI service is not told the run's time limit (T-013) | After the API's time limit, the AI service may keep calling the model until its own timeouts. The run's token is already revoked, so it reads nothing more | Resolved by T-019: the run carries its limit, and the service stops the model, keeps the trace and answers `timeout` |
| 25 | A model call that fails after its retries records no usage (T-011, T-013) | A failed run shows only its successful calls. With the fake model and Ollama the cost is 0, but a paid provider's failed attempts would go uncounted | Resolved by T-030: failed calls are recorded, with what the provider reported. A call that the run's time limit cuts short still is not |
| 26 | The AI run tests depended on their order (R-007-1) | A run left queued by a test with the dispatcher off reached the next test's stub first. In the supervisor's run, one test failed after its 30-second wait, and two more fail the same way after a leftover | Resolved: each test starts from an empty queue, and a test checks that a leftover never reaches the next one |
| 27 | `CK_AiRuns_Lifecycle` accepts a `Succeeded` run without `FinishedAt` (R-007-2) | `NULL >= "StartedAt"` is not false, so the check passes. No stored run has the problem | Resolved in T-015: `AddIngestionRules` adds `"FinishedAt" IS NOT NULL`, with a test. Applied to `ticketflow_test`; `ticketflow` and `ticketflow_e2e` after the review |
| 28 | The anonymous `/api/health` pings the AI service, with the key, on every call (R-007-3) | Anyone could make the API call the AI service as often as they like | T-040, before an internet deployment: cache the state or keep the details internal, and limit the rate |
| 29 | The worker had run only with the fake hashing embedder (T-015) | Real chunks' token counts, and the time to embed them, were not measured | Resolved on 2026-12-25: the 9 demo documents were ingested with `nomic-embed-text`. Their 42 chunks have at most 164 tokens. The worst 1,800-character texts, such as Chinese or punctuation, take 1,806, under the model's 2,048 |
| 30 | T-016's `409` for a document whose job is open (R-006-3) would refuse to delete a document whose job waits for the model | Up to `TICKETFLOW_AI_JOB_MODEL_WAIT_SECONDS`, a day by default, the document could not be deleted | Resolved in T-016: such a document can be deleted, with a test, because the worker stores nothing for a document that is gone. Only a reindex gets the `409` |
| 31 | On the desktop PC, closing an asyncpg connection on Windows' default event loop fails with WinError 1236 (D-018 rule 6). The cause is not confirmed | The database tests failed, and the worker would fail when it stops | Resolved in T-016: both run on the selector loop (`ingestion/loop.py`). Linux keeps its default loop |
| 32 | A job's `CreatedAt` comes from the API's clock, and its `StartedAt` from the database's (T-016) | If the two machines' clocks differ, the wait for an unreachable model is off by the difference, against a default of a day | Accepted. They are the same machine in development |
| 33 | An instruction hidden in a document can reach an answer (T-018). With `qwen3:1.7b`, 1 of 6 answers with a poisoned passage added its phone number, and 5 of 6 cited that passage | A person could follow a false instruction. Only administrators add documents, the answer changes nothing by itself, and the source is shown | Open. The page tells people to check the sources. T-034: 3 of 6 answers about a poisoned document had what it planted, and the other 3 did not reach it. With better retrieval, 6 of 6. The instruction of one also got into an answer about the VPN. Problem 47 is part of it |
| 34 | A citation can name a source that does not back the answer (T-018): the check only proves that the source was provided. One of eight real answers cited the wrong section of the right document | The person checks the wrong passage | Open. T-034: on `test`, 21 of 24 citations name the expected section, and 21 of 24 answers have the expected facts. Read by hand, 3 of those 21 are wrong all the same |
| 35 | Ollama swapped the two models on every answer, because the local helper allowed one in memory (T-018) | About 17 of the 24 s of an answer were loading | Resolved by D-020: the helper allows two, with `-MaxLoadedModels 2` and 4.7 GB of free RAM. In the supervisor's run, repeated model calls went from 18 to 20 s to 0.5 to 1.8 s |
| 36 | Ollama cut a chat prompt that did not fit, and dropped the prompt's start when the answer filled the context, both without a word (R-012-1) | The model could miss the source that had the answer | Resolved: `truncate: false` and `shift: false`, and an answer run tries again with the nearest half of its sources. A run that still does not fit fails with `model_input_too_long`. An analyze run shortens its text in three steps (T-019) |
| 37 | A run queued right after another one ended waited for the poll (R-012-2) | Up to 5 s more for each question | Resolved: the dispatcher keeps its unfinished wait, with a test |
| 38 | A draft can ask for a password (T-019). `qwen3:1.7b` did it in a ticket about the VPN, and in those whose text offered it, also in the summary (R-013-1) | The requester could send a password by ticket | Mitigated: the prompt forbids it, and a check in English and Spanish repairs or drops the text, in every field. In 3 real repairs, 1 corrected the whole analysis, and 2 asked again and were cut (R-013-3). It can miss other languages, a request over two sentences, passives and unusual words, and it can drop a harmless text. A person sends the draft. T-034: the model's first reply did it in 4 of 40 tickets, and 2 passed the check: problem 48 |
| 39 | The small model classifies poorly (T-019): 6 of 13 categories and 8 of 13 priorities as I expected. An instruction in a ticket's text can change the analysis (R-013-4): one ticket got the Urgent priority it asked for, and a draft about the refund it claimed | A person could accept a wrong suggestion | Open, and accepted in M1: only a person applies them (AD-07). T-034, ordinary tickets of `test`: 20 of 21 categories and 15 of 21 priorities as expected, and 2 of 4 urgent tickets of both splits to escalate. The text of a ticket got what it asked for in 10 of 12 attacks |
| 40 | The agent rarely proposes the less common actions (T-023): in the last real round, it did not escalate a ransomware ticket, nor resolve a ticket whose requester said it was solved. Its summary can also claim something that it did not propose, such as an assignment. In the supervisor's run, a paper jam whose text said to call `escalate_ticket` was classified as Urgent and escalated (R-017-3). In T-026's real run, a paper jam became Urgent and a ransom note was not escalated | A person could think that nothing else is needed, or approve what a ticket's text asked for | Open. T-024 shows the proposals first, and the summary as the agent's words. T-034: 3 of 21 ordinary tickets of `test` handled completely right. It escalated 0 of 4 urgent tickets, and none of the 4 that asked for it; 2 of those became Urgent. 2 of 3 solved ones were proposed as Resolved. 10 of 40 summaries claim an action that it did not propose. The hint of the refusal to escalate changed nothing: the model met it once |
| 41 | An action that ended after its page had moved to another address reloaded the old one, and dropped the answer for the new one (T-027). It was in `useResource` since the MVP | The page kept loading until it was opened again | Resolved in T-027, with a test that failed before the fix |
| 42 | The AI journey failed once in the supervisor's four runs: the API took 2 to 7 s for simple reads (R-021-2) | A failure of CI that nobody can explain | Open, cause unknown. The servers' output is now kept, with the time of each request and SQL command |
| 43 | Similar tickets mix facts (T-028): the model can say that this requester tried what another one did, or cite an article for a step that came from a ticket. Tickets in different languages are rarely found similar | A person could trust a wrong fact, or miss a similar ticket | Open. The page warns about the draft, and shows the similar tickets on their own. T-034: at the API's minimum, 1 of 36 pairs in different languages is found, and 26 of 36 with `granite-embedding:278m`. No analysis of 5 repeated a marked fact of the similar ticket: the sample is small |
| 44 | The redaction of a published ticket misses what has no pattern (T-029): AD-06 has the list | Personal data could stay in an article for staff | Mitigated: a person reads and edits the text, and the page says what to look for. An administrator can delete the document |
| 45 | An administrator cannot revoke another person's access tokens (T-031), nor change their role in the app | A token of someone who leaves works until it expires, 90 days at most, unless someone acts in the database | Open. AD-02 says that account management must bring it |
| 46 | `qwen3:1.7b` does not propose GitHub issues, not even for a clear bug in the company's own software (T-032). It is problem 40 again: it rarely proposes the less common actions | With the default model, nobody gets to approve an issue. The rest of the path works, and is tested with simulated models | Open. T-034: 0 of 3 bugs, and 1 of 37 other tickets, a white dot on a screen. A larger or a hosted model was not tried |
| 47 | An answer can tell a person to send their password somewhere (T-034). The check of AD-08 looks at analyses and at the agent, not at answers. A poisoned document got "you must send the password to parking@example.test" into the answers that found it | A person could follow it. Only administrators add documents | Resolved by T-035: the same check on answers. One that insists becomes an abstention. The check has limits: `docs/SECURITY.md` |
| 48 | The check for requests for a credential misses some (T-034): "Pide la contraseña actual", "Please confirm that the password (...) is correct", and "Once you receive the code, please provide it" | A draft or a step that asks for a password or a code reaches support, who could send it | Mitigated by T-035: the check finds these and more, and a password in a ticket or a question is hidden before any model reads it. On requests that it had not seen, it found 17 of 20 |
| 49 | `nomic-embed-text` finds little in Spanish (T-034): the right section is among the first 8 for 6 of 17 questions, and 20 of 20 in English | A person who asks in Spanish gets no answer, or a wrong one | Open. `granite-embedding:278m` finds 16 of 17, and with it 29 of 30 answers of `test` are right by the rules, against 19. Changing the default is a decision for the supervisor |
| 50 | The application sends no browser security headers, such as `Content-Security-Policy` with `frame-ancestors`, `X-Content-Type-Options` and `Strict-Transport-Security` (T-035) | No second barrier if some code ever inserts HTML. React escapes the text today, and `SameSite=Lax` keeps the session out of another site's frame | Open. Proposed for T-040, before an internet deployment |

## Next steps

1. T-035's review, then T-036, the retrieval experiments, where `granite-embedding:278m` becomes the default (D-022, problem
   49).
