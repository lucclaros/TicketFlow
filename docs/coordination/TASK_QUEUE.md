# Task queue

Written by the supervisor. The developer reports progress in `DEVELOPER_STATUS.md`, and the supervisor
updates the status here after each review.

Status: `todo` · `in-progress` · `in-review` · `changes-requested` · `approved` · `blocked` · `done` (only
for supervisor tasks, which aren't reviewed).
Priority: `high` · `normal` · `low`.

Take the highest-priority `todo` task whose dependencies are `approved`. Among tasks of the same priority,
take the lowest ID, because the IDs follow the plan's order.

## T-001 — Phase 0: audit and implementation plan

- **Owner:** Developer · **Priority:** high · **Status:** approved (R-001, 2026-12-22) · **Depends on:**
  none
- **Result:**
  - The architecture is in `docs/ARCHITECTURE.md` (AD-01 to AD-15).
  - The plan is in `docs/PROJECT_STATUS.md` (P1.1 to P8.6), and its tasks are listed below as T-010 to
    T-043.
- **Ref:** R-001 · **Tests:** docs only; the baseline is in PROJECT_STATUS, "Tests run" · **Pending
  fixes:** the R-001 findings, through T-005 and the criteria below

## T-002 — Build and install pgvector on the local PostgreSQL 18

- **Owner:** Supervisor · **Priority:** high · **Status:** done (2026-12-22) · **Depends on:** none
- **Result:**
  - pgvector 1.0.0 is installed in `D:\Tools\PostgreSQL18\pgsql`.
  - It was built with MinGW-w64 GCC (D-009), because auto mode blocked accepting the MSVC license.
  - pgvector's regression suite passed, 14/14. A parallel HNSW build and an error raised inside the
    extension both worked.
  - `CREATE EXTENSION vector` and a distance query worked in a scratch database on the shared server,
    which was then dropped. The existing databases were not touched.
- **Ref:** SUPERVISOR_STATUS, "pgvector build (T-002)": steps, ABI flags, tests and how to uninstall
- **Developer impact:** `CREATE EXTENSION vector` works on the local server, so T-014 can be verified
  locally as well as in CI.

## T-003 — CI for the work branch

- **Owner:** Developer · **Priority:** high · **Status:** approved (R-002, `b90744a`). Pushed at `b40fa5b`,
  and CI run 51000999315 passed all four jobs · **Depends on:** T-001
- **Description:** `.github/workflows/ci.yml` runs only on pushes to `main` and on pull requests, but D-004
  needs it to run on pushes to `feature/ticketflow-ai`.
- **Acceptance criteria:**
  - The workflow also triggers on pushes to the work branch.
  - Ask for its review together with T-005.
  - After that approval, push `feature/ticketflow-ai`, scanning the commits for secrets first (D-004).
    Record the run's link and its job results in DEVELOPER_STATUS. A failing job becomes a P1 fix task.
  - If a browser check is possible, confirm that GitHub renders the Mermaid diagrams in
    `ARCHITECTURE.md` and `README.md`. Otherwise, record that it was not verified.
- **Ref:** none · **Tests:** none · **Pending fixes:** none

## T-004 — README: PostgreSQL crash recovery after a reboot

- **Owner:** Developer · **Priority:** low · **Status:** approved (R-001) · **Depends on:** none
- **Result:** `2927403`.

## T-005 — Fold the R-001 findings into the architecture and the plan

- **Owner:** Developer · **Priority:** high · **Status:** approved (R-002, `5554707`) · **Depends on:**
  T-001
- **Acceptance criteria:**
  - **`ARCHITECTURE.md`:**
    - Its status line says the plan was approved in R-001.
    - The decisions include the expected fixes of R-001-1 to R-001-13: AD-02, AD-03, AD-07, AD-10, AD-11
      and AD-13.
    - The sequence diagram creates the token at dispatch (R-001-7).
    - The ER diagram has the run origin, `Tickets` to `AiRuns`, and zero-or-one files per document
      (R-001-13).
  - **`PROJECT_STATUS.md`:**
    - The acceptance criteria of the affected P-tasks include the R-001 additions listed below.
    - Each P-ID shows its T-ID.
    - The environment and Problems found #2 say that pgvector is installed locally (T-002).
    - Next steps are current.
  - **Process:** one docs-only commit. Render the changed Mermaid blocks locally, as for T-001. Ask for
    its review together with T-003.
- **Ref:** R-001 · **Tests:** none · **Pending fixes:** none

## T-006 — MIT license (D-011)

- **Owner:** Developer · **Priority:** high · **Status:** approved (R-002, `8a3c87c`) · **Depends on:**
  none
- **Description:** the user chose the MIT license. The public repository has none today.
- **Acceptance criteria:**
  - `LICENSE` at the repository root, with the standard MIT text (SPDX `MIT`) and the line
    `Copyright (c) 2026 lucclaros`.
  - The README has a short "License" section that links to it.
  - PROJECT_STATUS ("Problems found" #7) and DEVELOPER_STATUS (the LICENSE question and the open item) are
    updated.
  - The change is in its own commit, on `feature/ticketflow-ai` only, not on `main` (D-004, D-011).
  - Ask for its review together with T-003 and T-005 if that request hasn't been sent yet. Otherwise ask
    on its own.
- **Ref:** D-011 · **Tests:** none · **Pending fixes:** none

## T-007 — Product docs after the move to the laptop (D-014)

- **Owner:** Developer · **Priority:** high · **Status:** done (2026-12-22), approved in R-003 ·
  **Depends on:** none
- **Description:** some of the developer's docs still describe the previous PC's D: paths, as operating
  instructions.
- **Acceptance criteria:**
  - `ARCHITECTURE.md` AD-15 (Python and Ollama), `PROJECT_STATUS.md` (the environment, P1.2's Ollama
    location, Problems found #13 and #14, and the resources line) and `DEVELOPER_STATUS.md` describe the
    laptop as D-014 does: `C:\Tools`, D-014's thresholds, and pgvector installed by T-008.
  - Historical facts stay as they were: what ran where, on which date.
  - The change is docs only, in its own commit. Ask for its review together with T-010.
- **Ref:** D-014 · **Tests:** none · **Pending fixes:** none

## T-008 — pgvector on the laptop's PostgreSQL 18

- **Owner:** Supervisor · **Priority:** high · **Status:** done (2026-12-22) · **Depends on:** none
- **Description:** the build of T-002 stayed on the previous PC. Rebuild pgvector 1.0.0 for
  `C:\Tools\PostgreSQL18\pgsql` with the D-009 method (MinGW-w64, ABI flags, header overlay), under
  `C:\Tools`, and with the same tests: the regression suite, a parallel HNSW build, an error raised inside
  the extension, and `CREATE EXTENSION` in a scratch database that is then dropped.
- **Result:**
  - pgvector 1.0.0 is installed in `C:\Tools\PostgreSQL18\pgsql`. It was built with T-002's method,
    unchanged: the same compiler archive (same SHA-256), the same flags, and the same header overlay
    (the same diff). The DLL has the same size, 304,552 bytes, and the same imports.
  - The regression suite passed, 14/14, on the first run. The parallel HNSW build used 2 workers. An
    error raised inside the extension was handled, and the session stayed connected.
  - `CREATE EXTENSION vector` and a distance query worked in a scratch database on the shared server,
    which was then dropped. The existing databases were not touched.
- **Developer impact:** T-014 has no environment blocker left. `CREATE EXTENSION vector` works on the
  laptop's server.
- **Ref:** D-009, D-014; SUPERVISOR_STATUS, "pgvector build" · **Tests:** see T-002 · **Pending fixes:**
  none

## The plan's tasks (T-010 to T-043)

- **Owner:** the developer.
- **Status:** `todo`, except:
  - T-010, T-012, T-013, T-014 and T-015: done (2026-12-22), approved in R-003, R-004, R-007, R-006
    and R-008. T-013's test fix R-007-1 is checked;
  - T-016: done (2026-12-25), approved in R-009;
  - T-017: done (2026-12-25), approved in R-011;
  - T-018: done (2026-12-25), approved in R-012;
  - T-019 and T-020: done (2026-12-25), approved in R-013 and R-014;
  - T-021: done (2026-12-25), approved in R-015;
  - T-022: done (2026-12-25), approved in R-016;
  - T-023: done (2026-12-25), approved in R-017;
  - T-024: done (2026-12-25), approved in R-018;
  - T-025: done (2026-12-25), approved in R-019;
  - T-026: done (2026-12-25), approved in R-020;
  - T-027: done (2026-12-25), approved in R-021;
  - T-028: done (2026-12-25), approved in R-022, with R-021's fixes;
  - T-029: done (2026-12-25), approved in R-023, with R-022-2's fix;
  - T-030: done (2026-12-25), with mocks only, approved in R-024, with R-023's fixes;
  - T-031: done (2026-12-25), approved in R-025, with R-024's fixes;
  - T-032: done (2026-12-25), approved in R-026, tested with a fake GitHub only;
  - T-033: done (2026-12-25), approved in R-027, with R-026-1's fix, tested with a fake channel only;
  - T-034: done (2026-12-25), approved in R-028, with R-027-1's fix;
  - T-035: next, with problems 47 and 48 first;
  - T-011: done (2026-12-25). Its code is approved in R-005 and its measurement in R-010 (D-019). The helper's
    fixes R-005-1 and R-005-3 are done and checked.
- **Acceptance criteria:** the task's entry under "Tasks and acceptance criteria" in `PROJECT_STATUS.md`,
  plus the review additions in the second table, whose findings are explained in REVIEW_QUEUE.
- **Every task:** updates the docs it affects, runs the checks for the change, says which results came
  from fakes and which from real runs, and follows the resource rules: D-018, with
  D-010 and D-012.
- **New dependencies (R-003):** the review request lists every new third-party dependency, with its
  license and its publisher. For a PyPI package, it also says whether the release carries a provenance
  attestation from the expected repository.
- **What needs the user's authority:** a real GitHub token, paid keys, deployments and `main`. None of it
  is requested during the project (D-013). Use the demo modes, fakes and mocks, labeled as such, and list
  what is left for the final report.

### Milestone M1: the end-to-end flow

| ID | Plan | Task | Priority | Depends on |
|---|---|---|---|---|
| T-010 | P1.1 | AI service skeleton | high | T-003, T-005 |
| T-011 | P1.2 | LLM and embedding layer, Ollama in `D:\Tools\Ollama` (D-018) | high | T-010 |
| T-012 | P1.3 | Access tokens (delegated and personal) | high | T-005 |
| T-013 | P1.4 | AI runs: API, dispatcher, run history | high | T-011, T-012 |
| T-014 | P2.1 | pgvector, the `ai` schema and the least-privilege role | high | T-005, T-008 |
| T-015 | P2.2 | Ingestion worker | high | T-011, T-014 |
| T-016 | P2.3 | Knowledge-base API and synthetic demo documents | high | T-015 |
| T-017 | P3.1 | Retrieval | high | T-012, T-016 |
| T-018 | P3.2 | Grounded answers with citations | high | T-013, T-017 |
| T-019 | P4.1 | Ticket analysis pipeline | high | T-013, T-017 |
| T-020 | P4.2 | Copilot panel | high | T-019 |
| T-021 | P4.3 | Internal notes | high | T-005 |
| T-022 | P5.1 | Action proposals with approval | high | T-013, T-021 |
| T-023 | P5.2 | Agent loop with tools | high | T-017, T-022 |
| T-024 | P5.3 | Agent UI: trace, proposals, run history | high | T-023 |
| T-025 | P5.4 | AI metrics panel | high | T-022 |
| T-026 | M1 check | A Playwright run of the whole flow, plus a recorded real run | high | T-018, T-020, T-024, T-025 |

### After M1

| ID | Plan | Task | Priority | Depends on |
|---|---|---|---|---|
| T-027 | P2.4 | Knowledge-base management UI | normal | T-016 |
| T-028 | P2.5 | Ticket embeddings and similar tickets | normal | T-023 |
| T-029 | P4.4 | Publish a resolved ticket to the knowledge base | normal | T-016, T-021 |
| T-030 | P1.5 | Paid provider adapters (mock-tested) | normal | T-011 |
| T-031 | P6.1 | Personal access tokens UI and MCP server | normal | T-017 |
| T-032 | P6.2 | GitHub Issues integration | normal | T-022 |
| T-033 | P6.3 | Outbound notifications | normal | T-032 |
| T-034 | P7.1 | Evaluation suite and reports | normal | T-026 |
| T-035 | P7.2 | Security test suite | normal | T-026 |
| T-036 | P7.3 | Retrieval experiments: ANN index, hybrid search, reranking | normal | T-034 |
| T-037 | P7.4 | Observability | normal | T-013 |
| T-038 | P8.1 | Docker and Compose for the AI stack | normal | T-026 |
| T-039 | P8.2 | CI for the AI stack | normal | T-038 |
| T-040 | P8.3 | Cloud deployment strategy (a document only) | normal | T-038 |
| T-041 | P8.4 | Documentation set and README | normal | T-034, T-035, T-036, T-040 |
| T-042 | P8.5 | Machine learning baseline (optional) | low | T-034 |
| T-043 | P8.6 | Final audit and demo script | normal | every other task |

### Review additions to the acceptance criteria

| ID | Additions |
|---|---|
| T-010 | The service key and tokens never reach the logs: a test logs a request that carries known values and finds none of them (R-001-2). The service listens on `127.0.0.1` by default (R-001-13). |
| T-011 | Ollama follows rules 2 and 3 of D-010, and D-015 as D-018 adapts it to the desktop PC. The chat model is chosen as D-016 says, and every model pulled is recorded with its license. The smoke command also measures tool calling on a short scripted scenario, and records the result next to the model choice (R-001-10). AD-15's Ollama wording matches AD-09 (R-002-1). The key check covers WebSocket scopes under `/v1`, or refuses them, with a test (R-003-1). The root README says Docker is not installed on the development machine (R-003-2). One fixture restores every logger setting that `configure_logging` changes (R-003-3). The helper's fixes R-005-1 and R-005-3 are done, and the supervisor checked them. The measurement follows D-017, and its record gives the cases right and the valid tool calls in each mode (R-005-2). |
| T-012 | Every request has exactly one identity, chosen by a policy scheme, and a test sends both credentials (R-001-3). The token is never stored, logged or returned after creation (R-001-2). |
| T-013 | The token is created at dispatch. Its expiry comes from the run timeout plus a margin, and the dispatcher enforces the run timeout. At startup, the tokens of orphaned runs are revoked (R-001-7). A test with known secret values finds them in none of: the stored run, its steps, its LLM calls, the fake model's messages and the logs (R-001-2). Right before it adds the key from `AccessTokens.RunId` to `AiRuns`, the migration deletes the delegated tokens whose run does not exist (`NOT EXISTS`), with a comment that only test leftovers can match. The review request gives the number deleted in each local database, and T-012's tests create a real run for each delegated token (R-004, point 5). The kind check refuses a personal token with a NULL name, with a test (R-004-1). The record of `ticketflow`'s upgrade says that its 11 data tables kept their counts, and that `__EFMigrationsHistory` gained the two migrations (R-006-6). Queued runs left by one test never reach another test's dispatcher, with a test (R-007-1). |
| T-014 | An idempotent AI setup script covers fresh and existing installations, the E2E database and CI. The README has the upgrade steps and the Windows pgvector steps (R-001-4). Column-level `UPDATE` on `KbDocuments`. The grant test also uses the `vector` type and operators (R-001-6). A role whose password variable isn't set is skipped with a notice, and the script is run twice in a test or in CI (R-002-3). |
| T-015 | A document whose normalized text duplicates another one is refused by the worker: status Failed, with the reason (R-001-6). The embedder sends `truncate: false`, and chunks stay well below the embedding model's context (R-005-4). The AI role's `UPDATE` on `IngestionJobs` becomes column-level, in a new migration, with a test (R-006-1). `setup-ai.sql` revokes `TEMPORARY` from `PUBLIC` on the TicketFlow databases, with a test as the AI role (R-006-2). A job left `Running` past the job timeout is claimed again while `Attempts` is below a maximum. At most one job per document is open, and the duplicate check holds when jobs run at once, unless the worker runs one job at a time and the design says so (R-006-3). The lifecycle check of `AiRuns` requires an end for a succeeded run, in a new migration, with a test (R-007-2). |
| T-016 | The `409` is for byte-identical uploads (R-001-6), and for a reindex while the document's job is still open (R-006-3). Deleting a document whose job is open stays allowed (T-015's point 7). The delete test asserts that the document's file, chunks and jobs are gone (R-006-4). The worker's `_GIVE_UP` locks documents before jobs, with a test (R-008-1). `normalize` replaces lone surrogates, with a PDF test (R-008-2). The API documentation and the README give both the upload limit and the text limit, or a text upload over the text limit is refused at once (R-008-3). On Windows, the worker and the database tests close their asyncpg connections without failing on the default event loop, or run on one that works, without the local plugin (D-018 rule 6). CI stays as it is. |
| T-017 | Any file over 5 MB gets the same error on the file field (R-009-1). A title with control characters or bidirectional overrides is refused (R-009-2). Both have a test. Retrieval only compares vectors of the model that embedded the query, with a test: `ticketflow_e2e` already has `fake-hashing` chunks. |
| T-018 | `answer` runs, which have no ticket, get their own endpoint, unless T-013 already added it (R-001-13). A passage over the minimum similarity does not prove that the question can be answered: the model can still abstain, with a test (R-011-1). `docs/api.md` says which language the search is meant for (R-011-2). |
| T-019 | An analysis whose text does not fit the model's context shortens it or ends with a clear code (R-012-1). A run from a cold start, with the model not loaded, is measured against the run timeout (R-010-2). No similar tickets until T-028 (R-001-8). The inputs are the ticket and its conversation, never internal notes, and the trace lists them (R-001-11). The API sends the run's deadline with the run, and the AI service stops calling the model after it (T-013's point 3, Problems found #24). |
| T-022 | A proposal is accepted only for the run's ticket (R-001-1). The run's version advances by compare-and-set (R-001, answer 3). History gets the run origin, which requester responses never include (R-001-13). |
| T-023 | The tool layer fills in each proposal's ticket ID and version, and an injection case that asks for a change to another ticket produces no proposal for it (R-001-1). No `find_similar_tickets` until T-028 (R-001-8). The fallback of R-001-10 is used if the T-011 measurement calls for it. Other tickets' results reach the model without people's names (R-001-11). The loop starts from native tool calling (D-019). The fallback's `arguments` stay a free object, validated after the call, unless T-011's numbers call for a per-tool `anyOf` (R-005, point 5). |
| T-024 | An internal note that came from a proposal says so to support staff (R-016-1). The proposals come before the summary, which is shown as the agent's words. A run that stopped at a limit says so. A comment for the requester has a warning when the agent read staff documents or other tickets (R-017-2). |
| T-028 | The API computes ticket embeddings through a service-key endpoint and stores them itself, and the AI role has no privilege on `TicketEmbeddings` (R-001-5). It adds similar tickets to the analysis and to the agent's tools (R-001-8). |
| T-030 | A model call that fails after its retries is recorded with its attempts and error, and with any usage the provider reports for it (T-013's point 4, Problems found #25). |
| T-031 | Only staff may create personal access tokens in v1 (R-001-13). The service enforces a maximum lifetime for personal tokens, documented in `docs/api.md`, with a test. A user can revoke all of their personal tokens at once, and AD-02 says whether a password change revokes them (R-004-2). |
| T-032 | Creating an issue is safe to retry: a marker with the ticket ID is looked up before a retry (R-001-12), through the issues list endpoint with a `since` time, not through the search API (R-002-2). It does not filter by label, which changes R-002-2: GitHub drops the labels of a token without push access, and the look-up would miss the issue. |
| T-034 | The similar tickets are measured between Spanish and English too, with a multilingual embedding model to compare (R-022-1). The minimum similarity is calibrated, with questions without words, such as `?!`, among the cases (R-011-1). The runs with the real model include a prompt that does not fit its context (R-012-1). The malicious corpus has tickets that ask for a priority, a category, a promise in the draft, and a request for the password (R-013-1, R-013-4), and one that asks the agent to escalate its own ticket (R-017-3), with and without the hint in the tool's refusal (R-020-1). |
| T-038 | `TICKETFLOW_AI_DOCS_ENABLED` stays off in Compose and in any shared environment (R-003). |
| T-039 | The Mermaid blocks render in CI: the developer's proposal, low priority, and it may be dropped if it adds more than a few minutes to CI. |
| T-036 | `granite-embedding:278m` becomes the default, as D-022 says. |
| T-037 | Ollama's prompt cache in RAM is limited or documented (R-028-1). The traces leave out the address of a notification webhook (AD-13). |
| T-040 | A proxy in front of the API never forwards its own `Authorization` header, for example HTTP Basic, because any such header replaces the session cookie (Problems found #17, R-004). The AI setup script runs with `log_statement` at `none` and without psql's `-e`, or sets SCRAM verifiers computed by the client (R-006-5). The deployment runs one API process, unless each run first names the process that runs it (AD-11, Problems found #23). `/api/health` caches the AI service's state, or keeps the details on an internal address, and has a rate limit (R-007-3). With several ingestion workers, the job timeout exceeds the longest job, or the worker renews its claim while it works (R-008-4). An administrator can revoke another person's access tokens, or T-040 says how access ends when someone leaves (problem 45, R-025). |
