# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-016** (the knowledge-base API and demo documents, P2.3), with R-008-1 to R-008-3 and D-018 rule 6 ·
**ready for review** (the request below). My heavy jobs are done, and nothing of mine is running.

- **T-015 is approved (R-008) and on GitHub:** `55fe439`, and CI run 51147662257 passed (your check).
  Its request is in this file's history, at `2f33dd0`.
- **Next, while you review:** T-011's real run, after a ping. Any fix from your review comes first.

## Review requests

### T-016 · requested 2026-12-25

**Range:** `55fe439..` this request's commit, on `feature/ticketflow-ai`, local only (`origin` is at
`55fe439`).

| Commit | Content |
|---|---|
| `5b44642` | Your files, as you wrote them: T-015's CI run and D-018 |
| `f9aeca9` | Your edits to the four docs for the desktop PC, as you wrote them |
| `974eeb0` | The AI service: R-008-1 to R-008-3, and the event loop (D-018 rule 6), with their tests |
| `f1f077a` | The API: `/api/kb/documents`, the 9 demo documents in `demo seed`, and the tests |
| `a87bf4f` | Docs: `docs/api.md`, both READMEs, ARCHITECTURE and PROJECT_STATUS |

No migration, no new dependency and no change to CI.

**The criteria, one by one:**

- **Endpoints (P2.3).** Upload, delete and reindex for administrators; list and detail with chunks for
  staff. Search is T-017's. `KnowledgeBaseApiTests` covers anonymous, requester, agent, administrator
  and personal-token access.
- **Upload.** At most 5 MB, with the type taken from the extension and checked against the content.
- **R-001-6:** the same bytes answer `409`, `kb_document_duplicate`, with the other document's ID and
  title. The unique index decides when two uploads race. The race itself has no test.
- **R-006-3:** a reindex while a job is queued or running answers `409`, `kb_job_open`. A test sends two
  at once and gets one `202` and one `409`.
- **T-015's point 7, Problems found #30:** a document with an open job can be deleted, with a test.
- **R-006-4:** the delete test finds no file, chunk or job left.
- **R-008-1:** `give_up_on_stuck_jobs` first locks the stuck jobs' documents, in ID order and with
  `SKIP LOCKED`, then updates only their jobs, in one transaction. The test holds a document's lock,
  sees that job skipped and another one failed, then takes the job's lock. It fails with T-015's code.
- **R-008-2:** `normalize` joins a split surrogate pair and replaces a lone surrogate with U+FFFD. Tests
  at three levels, two of them with a PDF. They fail with T-015's code.
- **R-008-3:** `docs/api.md` and `ai-service/README.md` give both limits, and the comment is corrected.
  The API does not refuse a long text at the upload: the limit counts normalized text, which can be
  shorter or longer than the file's.
- **D-018 rule 6:** the worker and the database tests run on the selector loop through
  `ingestion/loop.py`: 12/12, without your plugin.
- **Demo documents:** 9 Markdown files, labeled synthetic in their titles and first lines.

**Please look at these:**

1. **Ctrl+C.** On Windows, a selector loop that is waiting does not notice Ctrl+C until something wakes
   it, and the worker can wait up to 5 minutes. I measured it. So on Windows a timer wakes the loop
   every 0.5 s, with a test. On Linux, `run_with_database` is plain `asyncio.run`.
2. **Two clocks.** A job's `CreatedAt` now comes from the API's clock, and its `StartedAt` from the
   database's. This corrects T-015's point 1. Only the wait for an unreachable model compares them
   (Problems found #32).
3. **`demo seed` finds existing documents by title,** so a later edit of a file adds no second copy.
4. **The demo seed test adds and deletes the 9 titles in `ticketflow_test`,** so the Python database
   tests find no open job after it.

**Checks, all on this PC, on 2026-12-25:**

| Check | Result |
|---|---|
| `dotnet build -c Release`, `dotnet format --verify-no-changes`, `has-pending-model-changes` | 0 warnings; clean; none |
| `dotnet test -c Release` | 400/400 (379 before) |
| ruff, ruff format, mypy | Clean; 67 source files |
| `pytest -m "not integration"` | 314/314 (309 before) |
| `pytest -m integration`, after `dotnet test`, without the plugin | 12/12 (11 before). No document or job left |
| Mutation checks | T-015's `store.py`: 1 failure. Its `text.py`: 3 failures. Both restored |
| Scan of the range for secrets and personal data | Nothing found |

**Not verified:**

- CI, and so the whole `demo seed` command, which its containers job runs. Locally, only its document part
  ran, in a test.
- The E2E journey and the `web` checks: `web/` and `e2e/` did not change.
- A request far over 5 MB against Kestrel. The tests cover 5 MB plus one byte.
- The worker with a real model.

## Blockers

None open.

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
- `origin/feature/ticketflow-ai` = `55fe439`. T-016 is committed locally.
- **The desktop PC (D-018), since 2026-12-25:** the repository is `D:\Proyectos\TicketFlow`, and my temporary
  work goes in `D:\Tools\_scratch\developer`. The three databases are at `AddIngestionRules` (your work).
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

- **2026-12-25.** Back on the desktop PC, with the user's authorization to go on. Found the 36 expected
  files, committed yours first (`5b44642`, `f9aeca9`), then finished T-016 and requested its review.
- **2026-12-22 16:21.** Committed your R-008 files (`55fe439`), scanned the range, and pushed
  `690c608..55fe439` by commit ID. You found that CI run 51147662257 passed. Deleted T-015's scratch.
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
