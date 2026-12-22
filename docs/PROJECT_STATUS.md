# Project status — TicketFlow AI

The single place to pick the work up from. It is kept current after every block of work, so another
session can continue without the conversation history. Coordination between the developer and the
supervisor sessions lives in `docs/coordination/` (see `AGENT_COORDINATION.md`).

Updated: 2026-12-22, by the developer.

## Current state

- **Product:** the TicketFlow MVP is complete and published, at `88ca4a2` on `main`. It covers accounts
  and roles, tickets, assignment, the status workflow, the conversation and timeline, the queue with
  search and filters, the dashboard, demo data, Docker and CI. TicketFlow AI adds AI features on top of
  it, on the branch `feature/ticketflow-ai`.
- **Phase:** phase 0 (audit and plan, task T-001). The architecture proposal is in
  [ARCHITECTURE.md](ARCHITECTURE.md) and the plan is [below](#implementation-plan). No AI code exists yet.
- **Environment:**
  - **PostgreSQL:** 18 portable, without pgvector, which is being built (T-002, blocked on the user
    accepting a license).
  - **AI runtimes:** Python 3.12 is available on D:; Ollama is not installed yet.
  - **Docker:** unavailable on this machine (virtualization is off in the firmware), so Compose is
    verified in CI.
  - **Resources (D-008):** on 2026-12-22 at about 03:50, C: had 11.3 GB free and the commit headroom was
    4.9 GB, mostly because of other applications. Heavy work runs one job at a time, nothing is written
    to C:, and Ollama runs only with at least 6 GB of headroom.

## Completed phases

| Phase | Result | Where |
|---|---|---|
| MVP stages 0–8 | Approved by the previous reviewer; CI passed all four jobs on `88ca4a2` | `README.md`, `docs/api.md` |
| Phase 0 — audit and plan | In review (T-001) | This file, `ARCHITECTURE.md` |

## Implementation plan

The order puts the [end-to-end flow](ARCHITECTURE.md#the-end-to-end-flow) first: a thin slice that makes
the whole flow work, milestone **M1**, and then the breadth. The flow is: a ticket is created, the AI
analyzes it with sources retrieved from the knowledge base, the agent queries TicketFlow through its tools
and proposes an action, a person approves it, the backend executes it, and the result, the audit trail and
the metrics are recorded and visible. Phase numbers are those of the project brief; the **Order** column
is the order of work. Every task:

- updates the documentation it affects;
- runs the checks for the change;
- says which results came from fakes and which from real runs.

Task IDs here are proposals, and the supervisor assigns the queue IDs.

### Before phase 1

- **T-003:** CI runs on pushes to `feature/ticketflow-ai`.
- **T-004:** README note on crash recovery (done in `2927403`).

### Milestone M1 — the end-to-end flow

| Order | Task | Phase |
|---|---|---|
| 1 | P1.1 AI service skeleton | 1 |
| 2 | P1.2 LLM and embedding layer, Ollama on D: | 1 |
| 3 | P1.3 Access tokens (delegated and personal) | 1 |
| 4 | P1.4 AI runs: API, dispatcher, run history | 1 |
| 5 | P2.1 pgvector, the `ai` schema and the least-privilege role | 2 |
| 6 | P2.2 Ingestion worker | 2 |
| 7 | P2.3 Knowledge-base API and synthetic demo documents | 2 |
| 8 | P3.1 Retrieval | 3 |
| 9 | P3.2 Grounded answers with citations | 3 |
| 10 | P4.1 Ticket analysis pipeline | 4 |
| 11 | P4.2 Copilot panel | 4 |
| 12 | P4.3 Internal notes | 4 |
| 13 | P5.1 Action proposals with approval | 5 |
| 14 | P5.2 Agent loop with tools | 5 |
| 15 | P5.3 Agent UI: trace, proposals, run history | 5 |
| 16 | P5.4 AI metrics panel | 5 |
| 17 | M1 check: a Playwright run of the whole flow, plus a recorded real run | — |

### After M1

| Order | Task | Phase |
|---|---|---|
| 18 | P2.4 Knowledge-base management UI | 2 |
| 19 | P2.5 Ticket embeddings and similar tickets | 2 |
| 20 | P4.4 Publish a resolved ticket to the knowledge base | 4 |
| 21 | P1.5 Paid provider adapters (mock-tested) | 1 |
| 22 | P6.1 Personal access tokens UI and MCP server | 6 |
| 23 | P6.2 GitHub Issues integration | 6 |
| 24 | P6.3 Outbound notifications | 6 |
| 25 | P7.1 Evaluation suite and reports | 7 |
| 26 | P7.2 Security test suite | 7 |
| 27 | P7.3 Retrieval experiments: ANN index, hybrid search, reranking | 7 |
| 28 | P7.4 Observability | 7 |
| 29 | P8.1 Docker and Compose for the AI stack | 8 |
| 30 | P8.2 CI for the AI stack | 8 |
| 31 | P8.3 Cloud deployment strategy | 8 |
| 32 | P8.4 Documentation set and README | 8 |
| 33 | P8.5 Machine learning baseline (optional) | 8 |
| 34 | P8.6 Final audit and demo script | 8 |

### Tasks and acceptance criteria

#### Phase 1 — AI infrastructure

**P1.1 AI service skeleton.**

- `ai-service/` contains a FastAPI app, package `ticketflow_ai`, on Python 3.12, with dependencies locked
  (uv; pip fallback per AD-15). Tools and caches stay on D:.
- Settings come from the environment through pydantic-settings, and `.env.example` lists every variable
  without values.
- `GET /health` reports the version and the configured providers.
- `/v1/*` requires the service key: without it the answer is `401`, and the key is compared in constant
  time.
- Logs are JSON and carry a request ID taken from the incoming header.
- ruff, mypy and pytest pass locally. A CI job runs them, and the CI result is recorded after the first
  push.

**P1.2 LLM and embedding layer.**

- Interfaces `ChatModel` and `Embedder`, with these providers:
  - `fake`: scriptable chat, and hashing embeddings of 768 dimensions;
  - `ollama`: chat with tools and JSON-schema output, and embeddings.
- Timeouts, retries (on timeouts, `429` and `5xx` only, with backoff and jitter) and usage are recorded
  per call: tokens, latency and cost.
- Tests use the fake provider and an `httpx.MockTransport` that plays Ollama. They cover a retry
  happening, no retry on `4xx`, a timeout, and how usage is counted.
- Ollama is installed under `D:\Tools\Ollama` with `OLLAMA_MODELS` on D:. It is started on demand with
  `OLLAMA_KEEP_ALIVE=0`, and only with at least 6 GB of commit headroom (D-008).
- **Models (D-008):** a chat model of at most about 2 GB on disk, and `nomic-embed-text` for
  embeddings. Nothing else is pulled.
- A smoke command runs one chat call and one embedding call against the real local Ollama, and its
  measured latency and tokens are recorded here. The chat model is chosen from that measurement, and the
  choice is recorded in this plan.

**P1.3 Access tokens.**

- A table `AccessTokens` (kind delegated or personal, SHA-256 hash, user, scopes, expiry, revocation,
  and the run for delegated tokens), and a bearer authentication handler.
- Tokens are read-only: only the `GET` endpoints that opt in accept them. Every write stays cookie-only,
  with antiforgery.
- Integration tests show that:
  - a delegated token sees only what its user sees, through the same endpoints as the UI;
  - an expired, revoked or unknown token gets `401`;
  - a user who lost their staff role gets `403` immediately;
  - a token calling a write endpoint is rejected;
  - the token itself is never stored.

**P1.4 AI runs.**

- Tables `AiRuns`, `AiRunSteps` and `LlmCalls`.
- `POST /api/tickets/{id}/ai/runs` is for staff only, rate limited per user, and answers `202` with a run
  ID. `GET /api/ai/runs/{id}` returns the run.
- A background dispatcher limits the number of concurrent runs, creates and revokes the delegated token,
  and calls `POST /v1/runs` with the service key.
- The AI service executes a first run kind with the fake provider.
- Results, usage and the trace (steps labeled deterministic or model) are stored.
- On startup, orphaned runs are marked failed. If the AI service is down, the run fails with a clear
  error and ticketing still works (the API health shows AI as degraded).
- .NET tests use a stub AI service, and Python tests cover `/v1/runs`.

**P1.5 Paid provider adapters.**

- Anthropic and OpenAI adapters over their official SDKs implement the same interfaces, including usage
  and cost from configured prices.
- Tests use mocked transports only, and no key is needed to run them.
- Using a real key is documented, and it requires the user's authorization.

#### Phase 2 — Knowledge base

**P2.1 pgvector and the `ai` schema.**

- **Setup scripts.** They create the `vector` extension (as superuser) and the roles
  `ticketflow_ai_access` (no login), `ticketflow_ai` and `ticketflow_ai_test`.
- **Migration.** It adds the `ai` schema with `KbDocuments`, `KbDocumentFiles`, `KbChunks`
  (`vector(768)`), `IngestionJobs` and `TicketEmbeddings`, and the grants of AD-03.
- **Images.** CI and Compose use `pgvector/pgvector:1.0.0-pg18`.
- **Grant test.** It connects as the AI test role: inserting and searching chunks works, while selecting
  from `"Tickets"` or `"AspNetUsers"` fails with a permission error.
- **Verification.** Verified in CI, and locally once T-002 is done.

**P2.2 Ingestion worker.**

- It claims jobs with `FOR UPDATE SKIP LOCKED`.
- Extraction covers Markdown, TXT and PDF (with pypdf, keeping page numbers, and with size and page
  limits). Text is normalized, chunked (AD-10) and embedded in batches.
- Each document's chunks are replaced in one transaction, and document and job statuses are updated.
  Duplicates (same normalized hash) are refused, and a reindex job re-embeds.
- Unit tests cover the extractors and the chunker. Integration tests run against pgvector: ingesting,
  re-ingesting and deleting.

**P2.3 Knowledge-base API and demo documents.**

- **Endpoints.**
  - **Upload** (administrators): Markdown, TXT or PDF, at most 5 MB, with the content type sniffed.
  - **Lists and detail with chunks:** staff.
  - **Delete and reindex:** administrators.
  - **Search:** delegated and personal tokens may search, with the `kb:read` scope.
- **Demo data.** `demo seed` adds a set of synthetic help-desk documents, labeled synthetic, and queues
  their ingestion.
- **Tests.** An authorization matrix, a duplicate upload answering `409`, and a bad type or size
  answering `400`.

**P2.4 Knowledge-base management UI.**

- **Pages:** a list with status and chunk count, upload, delete with confirmation, reindex, and a
  document view with its chunks.
- **States:** loading, empty and error.
- **Tests:** Vitest.

**P2.5 Ticket embeddings and similar tickets.**

- Creating a ticket queues an embedding job in the same transaction (an outbox), and a backfill command
  covers existing tickets.
- `GET /api/tickets/{id}/similar` starts from `VisibleTo`.
- The `find_similar_tickets` tool and the copilot's similar-tickets field use it.
- Integration test: a near-duplicate ranks first.

#### Phase 3 — RAG

**P3.1 Retrieval.**

- `POST /v1/retrieval/search` (service key) embeds the query and searches by cosine distance with the
  audience filter, the top K and the threshold.
- `GET /api/kb/search` computes the audiences from the role. It is for staff, and tokens need
  `kb:read`.
- With the fake embeddings, the expected chunk ranks first, and documents outside the audience never
  appear.

**P3.2 Grounded answers with citations.**

- **Run kind `answer`.** If nothing passes the threshold, it abstains without calling the model.
  Otherwise the model returns a structured answer (answerable, answer, citations). Every citation must
  reference a provided chunk, with one repair attempt, and the run abstains after that.
- **UI.** "Ask the knowledge base", with sources (document, heading or page, chunk text).
- **Tests.** They use the scripted fake: an invalid citation, the abstention path, and a document with
  injected instructions that the answer does not follow.

#### Phase 4 — AI Copilot

**P4.1 Ticket analysis pipeline.**

- **Run kind `analyze`.** It reads the ticket and its conversation through the API with the delegated
  token, retrieves knowledge-base chunks, and makes one structured model call.
- **Output fields:** summary, intent, category (one of the active ones), priority, missing information,
  escalation (whether, and why), resolution steps with citations, and a draft reply.
- **Validation:** as in AD-08.
- **Tests:** with the fake.

**P4.2 Copilot panel.**

- A staff-only panel in the ticket view shows the run's progress and its results, with sources.
- **Applying a suggestion:** a category or priority suggestion opens the existing classification action,
  prefilled, so a person carries it out. The draft is editable and is posted through the existing comment
  endpoint.
- **States:** loading, error, empty and AI unavailable.
- **Tests:** Vitest.

**P4.3 Internal notes.**

- AD-05: a table, staff-only endpoints, and notes in the staff timeline.
- Tests show that requesters never see a note: in the conversation, the timeline, the history, the list,
  search, the dashboard or the ticket, whose version does not change.

**P4.4 Publish a resolved ticket to the knowledge base.**

- AD-06: deterministic redaction, a draft that staff can edit, a Staff audience and a link to the
  ticket.
- **Tests:** the redaction cases, and who may publish.

#### Phase 5 — AI agents

**P5.1 Action proposals.**

- AD-07, with these proposal kinds: classify, assign, status, internal note and escalate.
- **Creation:** proposals arrive in the run's result. The API validates each one (the kind is allowed for
  the role, the ticket is visible to the user, the payload is valid for its kind) and stores it as
  pending.
- **Decision:** approving or rejecting is for staff, through the cookie session.
- **Execution:** the existing domain operation runs as the approver, with the stored version, in one
  transaction. The proposal can be used once, becomes stale on `409` and expires after 24 hours. History
  records the run that originated the change.
- **Tests:**
  - an approver without permission is refused;
  - a double approval executes once;
  - two proposals from one run can both be approved, while a change by someone else in between makes
    the second stale;
  - a stale proposal executes nothing;
  - a requester gets `403` or `404`.

**P5.2 Agent loop with tools.**

- **Run kind `triage`.** Read tools go through the API. Write tools create proposals.
- **Tools:** only the tools allowed for the role are registered, each with Pydantic input and output
  schemas.
- **Limits:** steps, tool calls, timeouts, repeated-call detection and a token budget.
- **Trace:** the deterministic and model steps are labeled.
- **Tests (scripted fake model, fake API):**
  - the happy path creates the expected proposals;
  - a disallowed or unknown tool is refused;
  - every limit stops the loop;
  - a tool error is reported back to the model;
  - injection cases stay within the allowed tools.

**P5.3 Agent UI.**

- **Trace view:** steps, tool calls with arguments and results, and the deterministic and model labels.
- **Proposals:** approve or reject, with the stale case explained.
- **Run history:** per ticket and overall.
- **Tests:** Vitest.

**P5.4 AI metrics panel.**

- **Aggregates:** runs by kind and status, p50 and p95 latency, tokens, abstention rate, and proposals
  approved, rejected or stale.
- **UI:** shows an empty state until real runs exist.

**M1 check.**

- A Playwright journey runs the whole flow with the fake provider and says so: create a ticket, analyze
  it, check the sources, run the agent, approve a proposal, then see the ticket changed, the history and
  the metrics.
- One real run with Ollama is recorded here: steps, models and timings.

#### Phase 6 — MCP and external integrations

**P6.1 Personal access tokens and the MCP server.**

- **Tokens.** A UI to create, list and revoke personal access tokens. The token is shown once and
  expires.
- **Server.** An MCP server built on the official Python SDK (stdio). Its read-only tools call the API
  with a personal access token (AD-12).
- **Tests.** The SDK's client talks to the server, which talks to a fake API. A token without access
  gets nothing.
- **Docs.** How to connect Claude Desktop, Claude Code and the Inspector.

**P6.2 GitHub Issues.**

- AD-13: a "create GitHub issue" proposal, idempotent per ticket, with retries.
- A webhook endpoint validates `X-Hub-Signature-256` and ignores repeated deliveries; when the issue is
  closed, it adds an internal note.
- **Tests:** a fake GitHub server and demo mode. A real run is documented and needs the user's token.

**P6.3 Outbound notifications.**

- An escalation triggers a notification to a Discord or Slack webhook. Delivery uses an outbox and
  retries, with a demo mode.
- **Tests:** with a fake receiver.

#### Phase 7 — Evaluation and security

**P7.1 Evaluation suite.**

- **Data.** A synthetic, labeled dataset: questions with expected sources, unanswerable questions,
  tool-calling scenarios and injection cases.
- **Metrics.** Recall@K, Precision@K, MRR, citation accuracy, abstention, workflow success, latency and
  tokens. Groundedness is judged by an LLM, and labeled so.
- **Reports.** Reproducible, generated by a command. One real Ollama report is committed.
- **CI.** A smoke run with the fake provider, which is not reported as a metric.

**P7.2 Security test suite.**

- An authorization matrix covering every new endpoint and token kind, an injection corpus, rate limits,
  and upload validation.
- `docs/SECURITY.md` includes the threat model.

**P7.3 Retrieval experiments.**

- Exact search compared with HNSW on a larger synthetic set: recall and latency. Hybrid search (RRF) and
  reranking compared on the evaluation set.
- Each one is adopted only if its measured gain justifies it (AD-10). The results go in
  `docs/RAG_PIPELINE.md`.

**P7.4 Observability.**

- A correlation ID from the browser request through .NET and Python logs, readiness checks, and AI
  health visible in the UI.

#### Phase 8 — Infrastructure and portfolio

**P8.1 Docker and Compose.**

- **Images.** An AI service image, and a worker built from the same image.
- **Compose.** The `pgvector/pgvector:1.0.0-pg18` image, an init script for the roles and the extension,
  and an optional Ollama profile (or Ollama on the host).
- **Behavior.** Migrations and the demo stay explicit steps, and the AI service is internal only.
- **Verification.** Verified in CI, since Docker is unavailable locally.

**P8.2 CI for the AI stack.**

- The jobs `ai-service`, `e2e` (with the AI flow, using the fake) and `containers` (every image) pass on
  the work branch.

**P8.3 Cloud deployment strategy.**

- `docs/DEPLOYMENT.md` compares platforms that offer managed PostgreSQL with pgvector, with estimated
  costs. It is a document only: nothing is created or paid for without the user's authorization.

**P8.4 Documentation set.**

- The README presents TicketFlow AI.
- `RAG_PIPELINE.md`, `AGENTS.md`, `SECURITY.md`, `EVALUATION.md`, `DEPLOYMENT.md` and
  `INTERVIEW_GUIDE.md` are complete, and every figure in them comes from a recorded run.

**P8.5 Machine learning baseline (optional).**

- A scikit-learn baseline (TF-IDF with logistic regression) for category and priority, compared with
  the LLM on the same split.
- The data is synthetic and labeled as such, and its limitations are stated.

**P8.6 Final audit and demo script.**

- Every check passes, there are no open P0 or P1 findings, and there is a reproducible demo script for
  an interview.

## Modified files

In phase 0, on `feature/ticketflow-ai`:

| File | Change |
|---|---|
| `AGENT_COORDINATION.md`, `docs/coordination/*` | Coordination files: the supervisor's, and `DEVELOPER_STATUS.md` |
| `docs/ARCHITECTURE.md` | New: target architecture and decisions AD-01 to AD-15 |
| `docs/PROJECT_STATUS.md` | New: this file |
| `README.md` | T-004: PostgreSQL crash recovery after a reboot |

## Architectural decisions

Proposed in [ARCHITECTURE.md](ARCHITECTURE.md#decisions):

| ID | Decision |
|---|---|
| AD-01 | .NET stays the system of record; Python only for AI |
| AD-02 | Authorization stays in the backend; tools call the API with a delegated token for the user |
| AD-03 | EF Core owns the schema; the AI service has a least-privilege role on the `ai` schema |
| AD-04 | AI features are staff-only in v1 |
| AD-05 | Internal notes in a separate staff-only table |
| AD-06 | Resolved tickets enter the knowledge base only through redacted staff publication |
| AD-07 | Proposals bound to a ticket version, used once, executed as the approver |
| AD-08 | Prompt-injection defense in depth |
| AD-09 | LLM layer: fake and Ollama with small models (D-008); paid adapters mock-tested |
| AD-10 | Exact vector search first; ANN index, hybrid search and reranking only with measured gains |
| AD-11 | One bounded agent; asynchronous, recorded runs |
| AD-12 | MCP: official Python SDK, read-only first, acting as a real user |
| AD-13 | GitHub Issues as the first integration |
| AD-14 | Synthetic, labeled evaluation data; metrics from real runs only |
| AD-15 | Python 3.12 with uv on D:; native Windows development; Compose and pgvector verified in CI |

The user's own decisions (pgvector built locally, Ollama, the push policy, nothing new on C:) are in
`docs/coordination/DECISIONS.md`.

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

All of these ran on `feature/ticketflow-ai`, whose code equals `88ca4a2`. The E2E journey used a
throwaway local cluster with fresh credentials, because the stable E2E password was lost with the
temporary folder after the reboot; the user's databases were not changed.

## Problems found

| # | Problem | Impact | Plan |
|---|---|---|---|
| 1 | CI runs only on `main` and pull requests | Work-branch pushes would not be checked | T-003 |
| 2 | pgvector is not installed locally, and needs an MSVC or MinGW toolchain | Phase 2 database work can't be run locally yet | T-002 (user action); CI with the pgvector image meanwhile |
| 3 | pgvector is not a trusted extension | A superuser must create it in every database | Setup scripts (P2.1) |
| 4 | Docker is unavailable locally (virtualization off) | Compose is verified only in CI | P8.1 |
| 5 | Intermittent Chrome sign-in failure from the MVP, cause unconfirmed | E2E flakiness | The E2E keeps an authentication log and a trace on failure; watch it |
| 6 | `ResolvedAt` has no index; dashboard queries not measured with volume | Possible slowness at scale | Measure with the P7.3 dataset |
| 7 | No LICENSE in a public repository | All rights reserved | Needs the user's decision (question in DEVELOPER_STATUS) |
| 8 | The antiforgery filter covers every write request | The GitHub webhook receiver needs an explicit, narrow exemption; tokens are read-only and need none | P6.2 |
| 9 | The rate limit is per IP address | Behind a proxy it needs forwarded headers | P8.3 |
| 10 | Local Python is 3.12.0; CI will use the latest 3.12.x | Small patch-level drift | Acceptable; noted |
| 11 | The GPU (RX 6700 XT) may not be supported by Ollama on Windows | Local models may run on the CPU and be slow | Measure in P1.2; choose the model size from that |
| 12 | The temporary folder is cleared by reboots | Ephemeral local E2E credentials are lost | A throwaway cluster on D: (D-008), or a stable `E2E_PASSWORD` |
| 13 | Auto mode refused running a newly downloaded binary on 2026-12-15 | Installing uv and Ollama (P1.1, P1.2) may need the user | Python: fall back to pip in a venv; Ollama: record a blocker if refused |
| 14 | Little free space on C: and little commit headroom (D-008) | Heavy jobs are serialized. Ollama can't run below 6 GB of headroom, and the M1 real run may wait for the user to free memory | Check before each heavy step. Below 10 GB free on C:, record a blocker. Fake-provider results are never presented as real |

## Next steps

1. The supervisor reviews T-001: this file, `ARCHITECTURE.md` and T-004.
2. Once it is approved: T-003, then M1 in the order above, starting with P1.1.
3. In parallel, the supervisor works on T-002 (pgvector), which needs the user to accept the MSVC license
   or approve the MinGW alternative.
