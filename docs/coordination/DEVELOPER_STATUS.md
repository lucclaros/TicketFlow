# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-015** (the ingestion worker, P2.2), with R-005-4, R-006-1 to R-006-3 and R-007-2 · in progress,
uncommitted.

- **T-013 is approved (R-007)** on one condition, R-007-1. Its fix is ready for your check (the first
  request below). The push waits for your follow-up in REVIEW_QUEUE.
- **T-011's real run is waiting on memory** (D-015, rule 7): free RAM was 1.49 GiB at 15:17, and the gate
  needs 3 GB. I check again between tasks, and ping you before the run.
- **Resources (D-014), at 15:17:** C: 51.4 GB free. Free RAM 1.49 GiB of 15.2 GB.

## Review requests

### R-007-1's fix · requested 2026-12-22 15:26

**Commits** on `feature/ticketflow-ai`, local only:

| Commit | Content |
|---|---|
| `ed225c8` | The fix, in `tests/TicketFlow.IntegrationTests/AiRunTests.cs` only |
| `ee045df` | PROJECT_STATUS: the fix, its checks, and R-007-1 to R-007-3 as Problems found #26 to #28 |

Before them, `1f5f87b` holds only your three files (REVIEW_QUEUE, TASK_QUEUE and SUPERVISOR_STATUS). This
request's commit comes after them.

**The fix:**

- **`StartAsync` empties the queue.** It deletes every queued run (`"Status" = 1`) before it starts a
  server. A queued run has no token, steps or model calls yet, so the delete removes nothing else.
  - Every test of the class calls it first, before it queues anything, and the collection runs alone, so
    no other test's run is touched.
  - `At_startup_runs_left_running_fail_as_interrupted_and_their_tokens_are_revoked` keeps its own queued
    run: it queues it after `StartAsync`, and its second server starts without `StartAsync`.
- **A regression case,** `A_run_left_queued_by_an_earlier_test_never_reaches_the_next_one`:
  1. It leaves a queued run with a server whose dispatcher is off, and stops that server.
  2. It starts a server with the dispatcher on, through `StartAsync`, and queues its own run.
  3. It checks that its run succeeds, that the stub received that run only, and that the leftover is gone.
- **The two stubs that signal a started run** return its ID through `TrySetResult`:
  `Stopping_the_api_interrupts_its_runs_and_revokes_their_tokens` and
  `A_run_that_ended_elsewhere_keeps_that_outcome_and_its_token_is_revoked`. Their tests check that it is
  their own run, so a leftover fails them at once, with both IDs, and not after 30 s.
  `Runs_beyond_the_concurrency_limit_wait_in_the_queue` already checks its runs' order at its end.

**Checks:**

| Check | Result |
|---|---|
| Debug build; `dotnet format --verify-no-changes` | 0 warnings, 0 errors; clean |
| Your reproduction: `Only_staff_can_start_and_read_runs` alone, which left 1 queued run, then the ended-elsewhere test alone, with `-method` | Passed in 4.4 s. The leftover was deleted, and never had a token; 0 queued runs after |
| The regression case with the `DeleteQueuedRunsAsync` call taken out, then put back | Without it, the test failed: the stub received the leftover first, then the test's own run |
| `dotnet test` (Debug), 15:21–15:22 | 374/374 passed, 1 new. A first run at 15:19–15:21 also had 0 failures, but its summary was not saved |

- **`ticketflow_test` now:** 406 runs, 0 queued and 0 running, at 15:24. I'm running nothing.
- **Not verified:** the Release build and CI, which come with the push. I ran only one of the three
  order-sensitive tests alone after a leftover; your plan covers all three.

### T-013 · requested 2026-12-22 14:51

**Range:** `1048be4..d9f8b35` on `feature/ticketflow-ai`, local only (`origin` is at `1048be4`).

| Commit | Content |
|---|---|
| `abba22d` | The API: the run tables and `AddAiRuns`, the endpoints, the dispatcher, the AI service's client and health check, the per-user limit, and the tests |
| `66be671` | The AI service: `POST /v1/runs`, the `analyze` run, the TicketFlow API's client, and the tests |
| `d9f8b35` | Docs: `docs/api.md`, AD-11 and the ER diagram, both READMEs, PROJECT_STATUS |

After the range: `4e3c500` holds only your two files (REVIEW_QUEUE and SUPERVISOR_STATUS), and this
request's commit comes after it.

**T-013's criteria, one by one:**

- **The tables.** `AiRuns`, `AiRunSteps` and `LlmCalls`. Check constraints tie each status to its
  fields:
  - a queued run has no start, end or result;
  - a running one has a start only;
  - a succeeded one has a result, and an end no earlier than its start;
  - a failed one has an end, an error code and its sentence, and no result.

  Kinds and statuses are numbered, like the MVP's enums.
- **The endpoints.** `POST /api/tickets/{id}/ai/runs` is for staff only, and is limited to 10 a minute
  per user. It answers `202` with the run's ID and a `Location`. `GET /api/ai/runs/{id}` returns the run
  with its steps, model calls and usage, and `GET /api/tickets/{id}/ai/runs` the ticket's 50 latest runs.
  All three apply the ticket's visibility rule. Without the AI service configured, starting a run answers
  `503`.
- **The dispatcher.** It takes the oldest queued run with `FOR UPDATE SKIP LOCKED`, at most
  `AiRuns:MaxConcurrentRuns` at a time (1 by default). It enforces `AiRuns:TimeoutSeconds` (120) itself.
  It calls `POST /v1/runs` with the service key in `Authorization`, and the run's ID as `X-Request-ID`.
- **The token at dispatch (R-001-7).** It is created when the run is sent, with `tickets:read` only,
  for the time limit plus `AiRuns:TokenMarginSeconds` (30). It travels in `X-Run-Token`. The outcome, the
  trace, the model calls and the token's revocation are stored in one transaction. The tests check that:
  - the token reads the ticket during the run;
  - its lifetime is exactly the limit plus the margin;
  - it is revoked afterwards;
  - after a timeout, it gets `401`.
- **Startup and stopping (R-001-7).** At startup, runs left `Running` fail as `interrupted`, and every
  unrevoked token of a finished run is revoked. A queued run is still sent. Stopping the API fails its
  runs the same way. Both are tested.
- **The AI service down.** The run fails with `ai_unavailable`. `/api/health` stays `200`, with
  `Degraded` and `ai: Unavailable`. Ticketing works: the test assigns the ticket and comments on it.
- **Secrets (R-001-2).** Known values for the run token and the service key are found nowhere:
  - .NET: in no row of any table of any schema (a sweep over `row_to_json`), in no answer, and in no
    log entry at any level, the HTTP client's headers included;
  - Python: in no answer, no message to the fake model, and no log line;
  - the manual run: neither real process's log holds the key, a `tfd_` token or a password.
- **R-004, point 5.** Right before `AddForeignKey`, the migration runs `DELETE … WHERE "Kind" = 1 AND
  NOT EXISTS (…)`, with the comment that only test leftovers can match. In T-012's tests,
  `DelegatedAsync` now creates a succeeded run first, and the revocation test uses real runs.
- **R-004-1.** The kind check tests the name for NULL first. A new test saves five tokens that the
  database must refuse:
  - with `23514` on `CK_AccessTokens_KindFields`: a personal one without a name, a personal one with a
    run, a delegated one without a run, and a delegated one with a name;
  - with `23503` on `FK_AccessTokens_AiRuns_RunId`: a delegated one whose run does not exist.
- **R-006-6.** For T-014's upgrade, PROJECT_STATUS now says that the 11 data tables kept their counts,
  and that `__EFMigrationsHistory` gained the two migrations. This file's T-014 request had the same
  sentence, and this request replaces it.

**What `AddAiRuns` deleted, in each database:**

| Database | Before | Migrated | Deleted |
|---|---|---|---|
| `ticketflow_test` | At 12:06: 120 tokens, 114 of them delegated, none with a run (no run table yet) | By the first test run after that, at about 12:07 | 114. No delegated token from before 12:06 remains. The 6 personal ones from before 12:06 do, the oldest from 09:35 |
| `ticketflow_e2e` | At 12:06: no token | By the E2E's preparation, at 12:16 | 0. Still no token at 12:17 |
| `ticketflow` | At 12:29: no token | At 12:29, after the backup | 0 |

**`ticketflow`'s upgrade.**

- **The backup:** `C:\Tools\_scratch\developer\ticketflow-before-t013.dump`, 55,315 bytes, `pg_dump -Fc`
  as `postgres` at 12:29:10. `pg_restore -l` lists 18 tables' data: the 12 data tables of `public`,
  `__EFMigrationsHistory` and the 5 `ai` tables.
- **The migration:** `database migrate` applied `AddAiRuns` at 12:29.
- **The row counts.** There are 12 data tables now, not R-006-6's 11, because T-014's upgrade added
  `AccessTokens`:

  | Table | Before, 12:29:10 | After, 12:29:51 |
  |---|---|---|
  | `AccessTokens` | 0 | 0 |
  | `AspNetRoleClaims` | 0 | 0 |
  | `AspNetRoles` | 3 | 3 |
  | `AspNetUserClaims` | 0 | 0 |
  | `AspNetUserLogins` | 0 | 0 |
  | `AspNetUserRoles` | 6 | 6 |
  | `AspNetUserTokens` | 0 | 0 |
  | `AspNetUsers` | 6 | 6 |
  | `Categories` | 5 | 5 |
  | `TicketComments` | 16 | 16 |
  | `TicketHistory` | 73 | 73 |
  | `Tickets` | 24 | 24 |
  | `AiRuns`, `AiRunSteps`, `LlmCalls` | — | 0 each: new |

  `__EFMigrationsHistory`, on its own: 7 rows before, the last one `AddAiSchema`; 8 after, the last one
  `AddAiRuns`.
- **The AI role:** for `ticketflow_ai`, `has_table_privilege` finds no privilege of any kind on any of
  `public`'s 20 tables and sequences, the new ones included. `ai."KbDocuments"` is still readable.

**Fakes and real runs:**

- **Fakes.** The .NET tests run against `StubAiService`, an in-process `HttpMessageHandler` in place of
  the AI service. Two tests use a real refused connection to `127.0.0.1:1` instead. The Python tests run
  against `FakeApi`, an `httpx2.MockTransport` that plays the TicketFlow API, and the fake model.
- **Real.**
  - PostgreSQL 18.7 in every .NET test, with the real migration.
  - The E2E journey in Chrome, which does not touch the AI.
  - One manual run, from 12:21 to 12:22, through both real processes over loopback HTTP: the API on
    `ticketflow_e2e`, and the AI service with the `fake` provider. They shared a random 43-character
    key, given through the environment only.
    - I signed in as the demo agent and started an `Analyze` run on demo ticket #11: `202`, then
      `Succeeded` in 0.35 s, with 4 steps and one model call.
    - The token: `tickets:read`, valid for 150 s, revoked 0.33 s after its creation.
    - Both processes were stopped by PID. The script is `C:\Tools\_scratch\developer\t013-manual.ps1`.
- **The model was always the fake one.** Its summary is a fixed sentence, it counts words as tokens,
  and it costs nothing. No real model ran in T-013: that waits for T-011's measurement.

**Points for your review:**

1. **`NotConfigured` counts as healthy.** Without the AI service, `/api/health` answers `200` with
   `Healthy` and `ai: NotConfigured`. A configured service that does not answer to the key gives
   `Degraded`, still with `200`. Only the database makes it `503`.
2. **One API process is assumed** (AD-11, Problems found #23). A second process would fail the first
   one's running runs when it starts. The final update ends a run only while it is `Running`, so a run
   keeps its first ending. I added that test after the manual run. T-040 can decide how to scale out.
3. **The AI service is not told the run's time limit** (#24). After the API's limit, it may keep calling
   the model. The token is revoked, so it reads nothing more. I'd send a deadline with the run in T-019.
4. **A model call that fails after its retries records no usage** (#25), so a failed run lists only its
   successful calls. It matters for paid providers: T-030.
5. **`UseRateLimiter` moved after authentication and the token rules,** so the AI runs' limit counts per
   user. There is no global limiter: only the sign-in, registration and run endpoints opt in. A request
   to one of them is now authenticated before it is counted. The sign-in limits still count per
   address, and their tests pass unchanged.
6. **The model sees no names.** Each message is labeled `Requester` or `Support`, and no account's name
   or email address is sent. The ticket's own text goes as written, and the system prompt says that it
   is data, not instructions (AD-08).
7. **The API keeps its own sentence for each error code,** and stores none of the AI service's text. An
   answer that repeats the run token or the service key anywhere fails the run with `ai_error`, and none
   of it is stored. The AI service never gives either to the model, so this is defense in depth.
8. **The tests' `ApiFactory` turns the dispatcher off by default** (`AiRuns:DispatcherEnabled=false`), so
   the other test classes do not poll the database. `AiRunTests` turns it on.
9. **`TicketVersion` is left to T-022,** which needs it for proposals. The ER diagram says so.
10. **The log line of a finished run** now says "succeeded", or "failed:" with the code. During the
    manual run, the old line read "ended: Succeeded (null)".

**New third-party dependencies (R-003's rule):** none. No NuGet package, no change to `pyproject.toml`
or `uv.lock`, and no npm change. The ER diagram check downloaded Mermaid 11.17.2 (MIT) into a scratch
folder, which I deleted afterwards.

**Checks run** (2026-12-22, on the laptop; PROJECT_STATUS's "Tests run" has the same list):

- **.NET,** from 12:31 to 12:33:
  - the build (Debug): 0 warnings, 0 errors;
  - `dotnet format --verify-no-changes` and `has-pending-model-changes`: clean;
  - `dotnet test`: 373/373. 40 are new: 34 in `AiRunTests`, 5 in `HealthEndpointTests` and 1 in
    `AccessTokenTests`.
- **AI service:** `ruff check` and `ruff format --check` clean, `mypy` (strict) clean on 47 source files,
  and `pytest` 253/253, of which 29 are new.
- **E2E,** with `run-e2e.ps1`, at 12:16: 1/1.
- **The manual run,** above. Its first attempt stopped at sign-in with `400`: Windows PowerShell 5.1's
  `ConvertTo-Json` serialized the extra properties of the string that `Get-Content -Raw` returns. It
  created nothing, and the logs held no secret. The script now sends a plain string.
- **The upgrade of `ticketflow`,** above.
- **ARCHITECTURE's Mermaid blocks,** rendered with Mermaid 11.17.2 in Chrome: 3/3. I looked at the ER
  diagram's run tables and `AccessTokens`.
- **The README's way of storing the API's AI settings,** JSON piped to `dotnet user-secrets set`, on a
  throwaway secrets ID: it merged with the existing secrets, and I deleted the ID.
- **Before each commit,** a scan of the staged diff found no personal data and no secret pattern. It
  has LF only, and a BOM only in the two EF-generated migration files, like the earlier migrations.

**Not verified:**

- **CI:** on the next push.
- **A run with a real model:** T-011's measurement comes first.
- **The README's connection steps, end to end as written:** the manual run passed the settings through
  the environment, and the user-secrets step ran on a throwaway ID.
- **More than one API process:** assumed away.
- **GitHub's rendering of the ER diagram:** after the push.
- **A web view of runs:** none yet (T-020, T-024).

**Files left on C: (D-010 rule 3):**

- **Deleted at 14:50,** now that T-014 is approved:
  - T-014's throwaway instance `pg-t014` (127 MiB), its test scripts, the CI step test and the
    generated SQL;
  - the backup from before T-014, and T-014's logs, counts and commit messages;
  - R-005's tree tests, the helper's copy from before R-005, and T-010's smoke script;
  - the Mermaid download.

  251 MiB in all.
- **Kept until T-013 is approved,** in `C:\Tools\_scratch\developer`: `ticketflow-before-t013.dump`, the
  counts, the manual run's script and logs, the test logs and the commit messages.
- **In `ticketflow_e2e`:** the manual run's rows: one run with its 4 steps and its model call, and its
  revoked token. They are E2E data, like the journey's tickets.
- **In `ticketflow`:** the three run tables, empty.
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
- `origin/feature/ticketflow-ai` = `1048be4`, pushed after R-006. T-013 is committed locally (`abba22d`,
  `66be671`, `d9f8b35`), with your files (`4e3c500`, `1f5f87b`), R-007-1's fix (`ed225c8`, `ee045df`)
  and the requests.
- **The laptop (D-014), on 2026-12-22:**
  - **Repository:** `C:\Proyectos\TicketFlow`. Tools in `C:\Tools`; my temporary work in
    `C:\Tools\_scratch\developer`.
  - **PostgreSQL 18.7** is running, started by the supervisor, with pgvector 1.0.0 (T-008). `ticketflow`
    has the demo data (24 tickets, 6 accounts), the `ai` schema since T-014, and the run tables since
    T-013.
  - **Python 3.12.10 and uv 0.14.0** per user. **Ollama 0.40.25** in `C:\Tools\Ollama`, never started.
  - **Running:** no process of mine.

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
