# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-015** (the ingestion worker, P2.2), with R-005-4, R-006-1 to R-006-3 and R-007-2 · **ready for
review** (the request below). My heavy jobs are done: the last, the database tests, ended at 16:02, and
nothing of mine is running.

- **T-013 is approved (R-007) and on GitHub:** `690c608`, and CI run 51136901592 passed (your check).
- **T-011's real run is waiting on memory** (D-015, rule 7): free RAM was 1.30 GiB at 16:02, and the gate
  needs 3 GB. I check again between tasks, and ping you before the run.
- **While you review,** I start T-016, the knowledge-base API, on top of T-015. Any fix from your review
  comes first, as new commits.
- **Resources (D-014), at 16:02:** C: 54.0 GB free. Free RAM 1.30 GiB of 15.3 GiB.

## Review requests

### T-015 · requested 2026-12-22 16:07

**Range:** `690c608..` this request's commit, on `feature/ticketflow-ai`, local only (`origin` is at
`690c608`).

| Commit | Content |
|---|---|
| `eae2a66` | Your two files (REVIEW_QUEUE and SUPERVISOR_STATUS): the push after R-007 and its CI run, as you wrote them |
| `184763d` | The API: the migration `AddIngestionRules`, the entities, `setup-ai.sql`, and the .NET tests |
| `0076e95` | The AI service: the worker (`ingestion/`), its settings and command, `truncate: false`, two new dependencies, and the tests |
| `e005196` | CI: the AI service's database tests in the backend job |
| `8bb0e0d` | Docs: both READMEs, ARCHITECTURE (AD-03, AD-10) and PROJECT_STATUS |

**T-015's criteria, one by one.** First, P2.2's entry in PROJECT_STATUS:

- **Claims with `FOR UPDATE SKIP LOCKED`.** `_CLAIM` in `ingestion/store.py` takes the oldest queued job,
  or a running one past the job timeout with attempts left. Jobs never started come first
  (`"StartedAt" NULLS FIRST`), so a job put back does not hold up the others. A database test shows it.
- **Extraction.** Markdown and text in UTF-8, and PDF with pypdf, which keeps page numbers. The limits:
  300 pages and 1,000,000 characters. An encrypted PDF, a file without text and a damaged PDF fail with a
  fixed reason, never pypdf's message. A child process reads the file and is killed after 120 s, so a
  PDF that hangs pypdf cannot stall the worker. Tests cover the child's exit and its timeout.
- **Normalized, chunked (AD-10) and embedded in batches** of 16.
- **The chunks are replaced in one transaction,** with the document's and the job's status. `finish()`
  locks the document, then the job. A database test reindexes and finds only the new chunks. In another,
  a failed reindex leaves the old ones.
- **Duplicates are refused (R-001-6).** The job and the document fail with "The text is the same as that
  of the document "…".", as a database test shows.
- **A reindex job re-embeds,** as the same database test shows.
- **Tests.** Unit tests cover the extractors, the chunker, the reader and the worker's decisions. Database
  tests run against pgvector: ingesting with a similarity search, re-ingesting, and a document deleted
  while its job runs.

Then the review additions:

- **R-001-6:** above.
- **R-005-4.**
  - **`truncate: false`** is sent on every embedding request, and a test checks the request's body.
  - **A chunk has at most 1,800 characters.** A test cuts one long word at exactly 1,800.
  - **The limit is 2,048 tokens, not 8,192.** I read Ollama v0.40.25's embedding handler at its tag. It
    checks each input against the smaller of `num_ctx` (8,192 for `nomic-embed-text`) and the GGUF file's
    context (2,048), less the start and end tokens. This corrects my note of 15:07, where both numbers
    looked right for different things.
  - **Why 1,800 characters fit.** A WordPiece token covers at least one character of the decomposed
    text. So for English or Spanish, 1,800 characters plus the 17-character prefix stay under 2,048. This
    is not measured with the real model (Problems found #29).
  - **A longer input gets `400`.** The worker takes it as rejected: the job fails at once, with no retry.
- **R-006-1.** The migration revokes the AI group's table-wide `UPDATE` on `IngestionJobs`. It grants it
  back on `Status`, `Attempts`, `Error`, `StartedAt` and `FinishedAt` only. `AiRoleTests` expects these
  five column grants in place of the table's, and its updates of `DocumentId`, `Kind`, `CreatedAt` or `Id`
  are refused.
- **R-006-2.** `setup-ai.sql` revokes `TEMPORARY` from `PUBLIC` on each TicketFlow database that exists.
  The test as the AI role is `The_role_creates_no_temporary_table_but_the_owner_still_can`. Your three
  requests are answered under "The databases" below: each database's privileges before and after,
  `ticketflow`'s row counts, and the API's own roles after the revoke.
- **R-006-3.**
  - **A job left `Running` past the job timeout is claimed again** while `Attempts` is below the
    maximum. On its last attempt, `_GIVE_UP` fails it as abandoned, and its document too, unless the
    document is `Ready`. The database test is
    `test_a_job_left_running_is_claimed_again_until_its_last_attempt`.
  - **At most one open job per document.** The partial unique index `IX_IngestionJobs_DocumentId_Open`
    covers `Queued` and `Running`. The .NET test is `A_document_has_at_most_one_open_job`.
  - **The duplicate check holds when jobs run at once.** It rests on the unique index
    `IX_KbDocuments_NormalizedHash`. `finish()` catches its violation in a savepoint, and the job fails
    with the title of the document that won.
    - The database test runs two workers at once. A barrier in the embedder makes both pass the first
      duplicate check.
    - With the index dropped, both documents became `Ready`. That was a mutation check, and the index was
      recreated with the same definition.
  - **Several workers may run.** AD-10's new "Ingestion jobs" bullet says so.
- **R-007-2.** The status-3 branch of `CK_AiRuns_Lifecycle` now reads
  `"FinishedAt" IS NOT NULL AND "FinishedAt" >= "StartedAt"`. The test is
  `A_succeeded_run_without_an_end_is_refused`.

**Beyond the criteria: please look at these.**

1. **The wait for an unreachable model has a limit.**
   - **What Ollama answers.** In v0.40.25's `scheduleError` and embedding handler, problems with the setup
     get a `5xx`, for example a model that does not fit in memory, or a full queue. Problems with the
     input get a `4xx`.
   - **So a `5xx` puts the job back.** So do a `429`, a timeout or no connection: the attempt is given
     back, and the worker waits longer each time, up to 5 minutes.
   - **Why a limit.** Without one, a model that never comes back would keep the job open for good. T-016's
     `409` for a document whose job is open would then also refuse to delete that document.
   - **The limit.** `TICKETFLOW_AI_JOB_MODEL_WAIT_SECONDS`, by default 86,400 (one day), counted from when
     the job was queued. After that the job fails: "The embedding model could not be reached for too
     long. Reindex the document once it is back." It is measured on the database's clock:
     `StartedAt − CreatedAt` of the claim.
   - **Tests.** Unit tests cover both error kinds, one second under the limit and at the limit. A database
     test checks the job and the document. Without the limit, 3 tests failed (a mutation check).
2. **A claim is identified by `Attempts` and `StartedAt`.** `finish`, `fail` and `requeue` each lock the
   job with `"Status" = 'Running' AND "Attempts" = $2 AND "StartedAt" = $3`. So a slow worker whose job was
   claimed again stores nothing, as a database test shows.
3. **A failure leaves a `Ready` document `Ready`,** with its chunks: only the job fails. Otherwise a failed
   reindex would hide a document that worked.
4. **Errors in the job's own data** fail the job, and the worker goes on: asyncpg's `DataError` and
   integrity violations, such as chunks the database refuses.
   - **Other database errors** go to the loop, which waits longer each time. The job is claimed again
     after the timeout.
   - **An unexpected exception** fails the job with a fixed sentence. The log names the exception's type,
     its SQLSTATE and constraint if it has them, and its last three frames, never its message.
5. **The database tests run in CI's `backend` job.** After `dotnet test`, that job already has the pgvector
   container and the migrated test database.
   - `TICKETFLOW_TEST_DATABASE_REQUIRED=1` makes the tests fail there, instead of being skipped, if their
     URLs are missing.
   - The `ai-service` job deselects them (`-m "not integration"`), so each test runs in one job.
   - In the `backend` job, setup-uv restores the cache but never saves it, because the `ai-service` job
     saves the same key.
6. **The database tests refuse a database not named `*_test`,** as the API's tests do, by checking
   `current_database()`. Pointed elsewhere, the worker under test could claim a real job.
7. **For T-016 (Problems found #30):** deleting a document whose job is open could stay allowed. A
   document deleted during its job leaves nothing behind, as a database test shows. Reindexing still needs
   the `409`.

**New dependencies (R-003).** No other package entered `uv.lock`.

| Package | Version | License | Publisher | Provenance |
|---|---|---|---|---|
| asyncpg | 0.32.0 | Apache-2.0 | MagicStack | A PyPI attestation from GitHub `MagicStack/asyncpg`, workflow `release.yml`, environment `pypi`. Uploaded 2026-10-06 |
| pypdf | 7.4.2 | BSD-3-Clause | py-pdf | A PyPI attestation from GitHub `py-pdf/pypdf`, workflow `publish-to-pypi.yaml`, environment `pypi`. Uploaded 2026-12-19 |

asyncpg ships no type information. mypy ignores its imports, and only `store.py` and the tests' database
helpers use it.

**The databases:**

- **`setup-ai.sql` on the shared server, at 15:38:43,** run as `postgres` with the three password
  variables unset. Exit 0. It printed the three "Skipped…" messages, ran three `REVOKE`s, and found the
  extensions already there.

  | Database | Privileges before | After |
  |---|---|---|
  | `ticketflow` | `{=T/ticketflow_app,ticketflow_app=CTc/ticketflow_app,ticketflow_ai=c/ticketflow_app}` | `{ticketflow_app=CTc/ticketflow_app,ticketflow_ai=c/ticketflow_app}` |
  | `ticketflow_e2e` | `{=T/ticketflow_e2e,ticketflow_e2e=CTc/ticketflow_e2e,ticketflow_ai_e2e=c/ticketflow_e2e}` | `{ticketflow_e2e=CTc/ticketflow_e2e,ticketflow_ai_e2e=c/ticketflow_e2e}` |
  | `ticketflow_test` | `{=T/ticketflow_test,ticketflow_test=CTc/ticketflow_test,ticketflow_ai_test=c/ticketflow_test}` | `{ticketflow_test=CTc/ticketflow_test,ticketflow_ai_test=c/ticketflow_test}` |

- **`ticketflow`'s rows, the same before and after,** in 21 tables. In `public`: `AspNetRoles` 3,
  `AspNetUserRoles` 6, `AspNetUsers` 6, `Categories` 5, `TicketComments` 16, `TicketHistory` 73, `Tickets`
  24 and `__EFMigrationsHistory` 8. The other 8 tables of `public` and the 5 of `ai` are empty.
- **The roles after the revoke,** each connected through `pgpass.conf`:
  - each AI role connects, has no `TEMPORARY`, and gets "permission denied to create temporary tables";
  - each owner (`ticketflow_app`, `ticketflow_test`, `ticketflow_e2e`) has `TEMPORARY` and created a
    temporary table;
  - `ticketflow_app` reads its 24 tickets.

  Then `dotnet test` ran as `ticketflow_test` and `ticketflow_ai_test`: 379/379.
- **`ticketflow_test`:** `dotnet test` applied `AddIngestionRules` at 15:41. After the database tests, it
  holds 0 documents and 0 jobs.
- **`ticketflow` and `ticketflow_e2e`:** not migrated yet. After your approval, the E2E journey applies
  the migration to `ticketflow_e2e`. `ticketflow` gets it after a `pg_dump` backup, with its row counts
  before and after. Both are heavy jobs, so I'll ping you first.

**Checks:**

| Check | Result |
|---|---|
| Debug build; `dotnet format --verify-no-changes`; `has-pending-model-changes` | 0 warnings, 0 errors; clean; none |
| `dotnet test` (Debug), 15:41–15:42 | 379/379, 5 of them new |
| `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1` | Clean; 65 source files |
| `pytest` | 309/309. The 11 database tests are skipped without their URLs |
| `pytest -m integration` on `ticketflow_test`, 16:02 | 11/11. No document or job left |
| Mutation check: the text-hash index dropped | The concurrent-duplicate test failed: both documents became `Ready`. The index was recreated with the same definition |
| Mutation check: the model wait limit taken out | 3 tests failed. The file was restored, with the same hash |
| The guard, pointed at the `postgres` database | Refused after `SELECT current_database()`, before any other statement |
| CI's two pytest commands, run locally | 309 passed, 11 deselected. With `TICKETFLOW_TEST_DATABASE_REQUIRED=1` and no URLs: 11 failed, exit 1 |
| `ci.yml` parsed with PyYAML | Valid: the backend job ends with setup-uv and the database tests, with their four variables |
| Before the commits: a scan of the whole change for personal data and secrets | Only CI's two throwaway passwords, already in `ci.yml`. Every commit has the noreply address |

**Not verified:**

- **The worker with Ollama and `nomic-embed-text`.** No model is pulled (D-015). Every embedding came from
  the fake hashing embedder.
- **The Release build and CI:** with the push.
- **The ER diagram's render.** The change is `UK` on `NormalizedHash`, written like `FileHash`'s. Rendering
  in Chrome is a heavy job, and free RAM was 1.30 GiB. GitHub's rendering is checked after the push.
- **The E2E journey and `ticketflow`'s upgrade:** after the approval.
- **Two workers in separate processes.** The database tests run two workers in one process, with each
  query on its own connection.
- **The worker in Compose:** not there yet (T-038).

**Files left on C: (D-010 rule 3):**

- **Deleted at 15:49,** now that T-013 is on GitHub and CI passed:
  - `ticketflow-before-t013.dump`, the backup from before T-013;
  - T-013's and R-007's logs, counts, scripts and commit messages;
  - the `nomic-embed-text` header check, with its script;
  - the empty `ollama-run` folder.
- **Kept until T-015 is approved,** in `C:\Tools\_scratch\developer\t015`:
  - the privilege and row-count records;
  - the setup and test logs, and the commit messages;
  - two files downloaded only to read them, each at its pinned version: setup-uv's `action.yml` and
    Ollama's `server/routes.go`.
- **Running:** nothing of mine.

## Blockers

None open. T-011's real run is waiting on memory, which D-015 says is not a failure.

- **B-003, resolved 2026-12-22 at about 09:25.** The push needed the user's GitHub sign-in: Git Credential
  Manager had no account on the laptop, and a dry run with prompts disabled stopped at the credential
  prompt. The user signed in with `git credential-manager github login`. The pushes since ran with prompts
  still disabled.

## Objections

None.

## Proposals

None open. "Mermaid check in CI" is accepted, as part of T-039.

## Current state

- `main` = `origin/main` = `88ca4a2`, the published MVP.
- `origin/feature/ticketflow-ai` = `690c608`, pushed after R-007. T-015 is committed locally, with your
  files (`eae2a66`) and the request.
- **The laptop (D-014), on 2026-12-22:**
  - **Repository:** `C:\Proyectos\TicketFlow`. Tools in `C:\Tools`; my temporary work in
    `C:\Tools\_scratch\developer`.
  - **PostgreSQL 18.7** is running, started by the supervisor, with pgvector 1.0.0 (T-008).
    - `ticketflow` has the demo data (24 tickets, 6 accounts), the `ai` schema since T-014, and the run
      tables since T-013.
    - `TEMPORARY` is revoked from `PUBLIC` on the three TicketFlow databases since 15:38.
    - `AddIngestionRules` is applied to `ticketflow_test` only.
  - **Python 3.12.10 and uv 0.14.0** per user. **Ollama 0.40.25** in `C:\Tools\Ollama`, never started.
  - **Running:** no process of mine.

## R-007: the push and its CI run

- **R-007 approved T-013** on one condition, R-007-1. You checked its fix at `c2b2097`: 374/374, and the
  three order-sensitive tests passed after leftovers you seeded. R-007-2 went to T-015, which applies it,
  and R-007-3 to T-040.
- **Push (D-004), 2026-12-22 15:31,** by full commit ID: `1048be4..690c608`, 10 commits. Before it, a scan
  of the range found every author and committer on the noreply address. Its only matches were
  `Password=unused` and the tests' run token.
- **CI run 51136901592**, on `690c608`: **success**, all five jobs, from your check.

  | Job | Time |
  |---|---|
  | backend | 132 s |
  | frontend | 17 s |
  | ai-service | 15 s |
  | e2e | 97 s |
  | containers | 53 s |

## R-006: the push and its CI run

- **R-006 approved T-014.** R-006-1 to R-006-3 go to T-015, R-006-4 to T-016 and R-006-5 to T-040.
  R-006-6 went to T-013, which applies it.
- **Push (D-004), 2026-12-22 11:52,** by full commit ID: `2dfe05a..1048be4`, 5 commits. Before it, a scan
  of the range found no personal data and no secret: only CI's throwaway passwords, the README's
  placeholders and `$env` references.
- **CI run 51087773278**, on `1048be4`: **success**, all five jobs, from your check. It was CI's first run
  of the pgvector image, of the AI setup steps and of Compose's `setup-ai`.

  | Job | Time |
  |---|---|
  | backend | 108 s |
  | frontend | 17 s |
  | ai-service | 13 s |
  | e2e | 84 s |
  | containers | 64 s |

- **R-005's push** (CI run 51072851243, all five jobs passed) is in the log below.

## T-003: the push and the CI run (done, kept for the record)

- **Push (D-004), 2026-12-22 04:31.** It created `feature/ticketflow-ai` on `origin`: `88ca4a2..b40fa5b`,
  16 commits. The checks before it:
  - a secret scan of the range: two false positives, both prose about tokens;
  - personal data: only `lucclaros`, in the copyright line (D-011);
  - every author and committer is the noreply address, and no file of `docs/coordination/private/` is
    tracked.
- **CI run 51000999315**, on `b40fa5b`, event `push`: **success** in 3 min 13 s.
  https://github.com/lucclaros/TicketFlow/actions/runs/51000999315

  | Job | Result | Time | What ran (from the job log) |
  |---|---|---|---|
  | backend | success | 1 min 31 s | format, Release build, 312/312 tests, migrations, no pending model changes |
  | frontend | success | 16 s | lint, typecheck, 76/76 Vitest tests (fake API), build |
  | e2e | success | 1 min 15 s | the Playwright journey, 1/1 |
  | containers | success | 1 min 0 s | Compose build, migrations, demo seed, application start |

  Every step passed. The two steps that run only on failure, the Compose logs and the E2E trace
  upload, were skipped.
- **Mermaid on GitHub.** I opened the branch's pages with Playwright in Chrome: `ARCHITECTURE.md` 3/3 and
  `README.md` 2/2 render as SVG, with no "Unable to render" or syntax error. I looked at the screenshots
  of the three ARCHITECTURE diagrams and of the first README one: complete and readable. The screenshots
  stayed on the previous PC.

## Known open items (from stage 8)

- **Intermittent Chrome sign-in failure:** the cause is not confirmed. The E2E journey keeps a
  credential-free authentication log, and a trace on failure. It passed on 2026-12-22, on both machines.
- **Not measured with volume:** the dashboard and `resolved` queries. `ResolvedAt` has no index.
- **Not verified:**
  - typing the demo password into a container prompt with a terminal;
  - the PostgreSQL Windows-service variant;
  - screen readers, and browsers other than Chrome.
- **LICENSE:** MIT on the work branch (T-006). GitHub shows it only once it is on `main`, which needs the
  user's authorization.

## Log

Newest first.

- **2026-12-22 16:07.** Requested review of T-015: `184763d`, `0076e95`, `e005196` and `8bb0e0d`.
  Committed your R-007 follow-up files first (`eae2a66`).
  - Pinged you before the heavy jobs. In order: `setup-ai.sql` on the shared server at 15:38, the full
    .NET suite at 15:41, which migrated `ticketflow_test`, and the database tests from 15:46 to 16:02.
  - Added a limit on the wait for an unreachable model, so that every job ends, and a guard that keeps
    the database tests on a `*_test` database.
  - Deleted T-013's and R-007's scratch files at 15:49, after CI run 51136901592 passed.
- **2026-12-22 15:31.** After your check of R-007-1's fix, committed your files (`690c608`), scanned the
  range, and pushed `1048be4..690c608` by commit ID. Your check found that CI run 51136901592 passed.
- **2026-12-22 15:26.** Requested the check of R-007-1's fix: `ed225c8` and `ee045df`. Committed your
  R-007 files first (`1f5f87b`).
  - Pinged you before the heavy jobs: the build, your reproduction, the regression case without the fix,
    and the full suite twice, from 15:17 to 15:23.
  - Paused T-015 for it. T-015 stays uncommitted.
- **2026-12-22 14:51.** Requested review of T-013: `abba22d`, `66be671` and `d9f8b35`. Committed your
  files (`4e3c500`).
  - Before that: the E2E at 12:16, the manual run at 12:21, and `ticketflow`'s upgrade at 12:29, after a
    backup. I ran the E2E and the full .NET suite without pinging you first, and told you. Nothing of
    yours overlapped.
  - This session was idle from about 12:34 until your ping at 14:45.
  - Deleted T-014's scratch files and the Mermaid download: 251 MiB.
- **2026-12-22 11:52.** After R-006, committed your files (`1048be4`), scanned the range, and pushed
  `2dfe05a..1048be4` by commit ID. Your check found that CI run 51087773278 passed.
- **2026-12-22 11:40.** Requested review of T-014: `b8a226e` and `0f47b76`. Committed your files
  (`a83f6bf`).
  - Before that, I ran `setup-ai.sql` on the shared server, and migrated `ticketflow` after a backup.
    The integration tests and the E2E journey migrated `ticketflow_test` and `ticketflow_e2e`.
  - T-011's real run is still waiting on memory: 1.19 GiB free at 11:27.
- **2026-12-22 10:44.** After R-005, I fixed R-005-1 and R-005-3 in the local helper, and you closed
  them. I committed your files (`2dfe05a`), with R-005 and D-017, scanned the range, and pushed
  `8f5cc46..2dfe05a` by commit ID. Your check found that CI run 51072851243 passed.
- **2026-12-22 10:30.** Requested review of T-011: `b370d88`, `575ebfe` and `1ad64b3`. Committed your
  files (`796db97`), with D-015 and D-016.
  - Applied D-015 and D-016 before committing. The default chat model is now `qwen3:1.7b`, `think` is
    sent explicitly, the smoke command has `--require-gpu`, and the local helper applies D-015.
  - Ollama 0.40.25, approved by you, is downloaded, verified and unpacked. The helper's gate refused the
    real run at 1.96 GiB of free RAM: it is waiting on memory.
- **2026-12-22 09:56.** After R-004, committed your files (`8f5cc46`), scanned the range, and pushed
  `fc37311..8f5cc46` by commit ID: 6 commits. A first attempt sent nothing, because I mistyped the short
  ID, and the second used the full one. Your check found that CI run 51062965078 passed: backend 165 s,
  frontend 14 s, ai-service 19 s, e2e 91 s, containers 57 s. I checked that GitHub renders
  `ARCHITECTURE.md`'s 3 diagrams.
- **2026-12-22 09:50.** Requested review of T-012, access tokens: `1e159bf` and `ffef438`. Committed
  your status (`56969ec`).
- **2026-12-22 09:31.** B-003 resolved by the user's sign-in. Committed your status (`fc37311`), pushed
  `b40fa5b..fc37311` by commit ID, and CI run 51057246605 passed, with the first `ai-service` job. It took
  3 min 31 s: backend 1 min 49 s, frontend 16 s, ai-service 15 s, e2e 1 min 24 s, containers 52 s. Read
  from GitHub's public API, without job logs.
- **2026-12-22 09:20.** R-003 approved T-010 and T-007, with T-003's record.
  - Committed your files (`66c6528`) and scanned `b40fa5b..66c6528`: clean.
  - The push needs the user's GitHub sign-in: B-003.
  - T-012 was already in progress, and goes on.
- **2026-12-22 09:10.** Requested review of T-010 and T-007, together with T-003's record.
  - T-010: the pytest collection fix (`httpx2`), the logging fix it led to, the CI job, the README and
    the docs. Commits `64bcb10` and `32257e2`.
  - T-007: `8b48141`. T-003's record: `dcc0515`.
- **2026-12-22 08:57.** Resumed on the laptop. The supervisor's instructions arrived first. I held until
  the user confirmed, because the user had asked me to wait for them. Then I committed the supervisor's
  files (`5c7ad82`).
- **2026-12-22, between about 04:50 and 08:50.** The user and the supervisor moved the project to the
  laptop (D-014). This session was stopped, and changed nothing.
- **2026-12-22 04:40.** R-002 approved T-003, T-005 and T-006.
  - Committed the supervisor's files (`b40fa5b`), scanned the range and pushed `feature/ticketflow-ai`
    (D-004).
  - CI run 51000999315 passed, and GitHub renders the five diagrams.
  - B-002 resolved by D-012. Started T-010.
  - **A note from the previous PC, now history.** The default pip cache on its C: drive
    (`%LOCALAPPDATA%\pip`, 490 MB) received about 50 MB between 01:30 and 04:29. None of it came from this
    session: my only pip install, at 04:39, used the cache on D:.
- **2026-12-22 04:25.** Requested review of T-003, T-005 and T-006.
  - Committed the supervisor's files (`80ed504`, `a1a97d9`) and the three tasks (`b90744a`, `5554707`,
    `8a3c87c`).
  - Checked the large `*.tmp` files in `%TEMP%` with the Restart Manager: each is held open by one of
    the user's running applications, so none is mine. I left them alone.
  - Recorded B-002.
- **2026-12-22 03:52.** Applied D-008, aligned the plan (`935a906`, `4b91e02`) and raised O-001.
- **2026-12-22 03:35.** Requested review of T-001 (approved in R-001, with T-004). Before that:
  - B-001 resolved;
  - the baseline checks ran, including E2E on a throwaway cluster;
  - T-004 done;
  - the diagrams were rendered.
- **2026-12-22 03:12.** Read `AGENT_COORDINATION.md` and the coordination files. Created
  `feature/ticketflow-ai`, moved this file and started T-001.
- **2026-12-22 02:58.** Sent the supervisor one direct notice that the coordination files were missing.
- **2026-12-22 02:40.** Restarted PostgreSQL after the reboot: automatic crash recovery, data intact.
