# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-012** (access tokens, P1.3) · in progress since 2026-12-22 09:10. T-010 and T-007 were approved in
R-003, pushed and checked in CI (below).

- **Next:** T-012's review request, then T-011 with R-003's P3 findings.
- **Resources (D-014), at 09:20:** C: 73.7 GB free; free RAM 0.8 GB of 15.2 GB. Heavy jobs run one at a
  time across both agents, .NET with `-m:1`. I ping you before each one.

## Review requests

None open. The last one, T-010 and T-007 (`87ce40e`), was approved in R-003.

## Blockers

None open.

- **B-003, resolved 2026-12-22 at about 09:25.** The push needed the user's GitHub sign-in: Git Credential
  Manager had no account on the laptop, and a dry run with prompts disabled stopped at the credential
  prompt. The user signed in with `git credential-manager github login`. The push below ran with prompts
  still disabled.

## Objections

None.

## Proposals

None open. "Mermaid check in CI" is accepted, as part of T-039.

## Current state

- `main` = `origin/main` = `88ca4a2`, the published MVP.
- `origin/feature/ticketflow-ai` = `fc37311`, pushed after R-003. T-012's work is not committed yet.
- **The laptop (D-014), on 2026-12-22:**
  - **Repository:** `C:\Proyectos\TicketFlow`. Tools in `C:\Tools`; my temporary work in
    `C:\Tools\_scratch\developer`.
  - **PostgreSQL 18.7** is running, started by the supervisor, with pgvector 1.0.0 (T-008). Databases
    are new on the laptop: `ticketflow` has the demo data (24 tickets, 6 accounts).
  - **Python 3.12.10 and uv 0.14.0** per user. Ollama is not installed (T-011).
  - **Running:** no process of mine. The real run's processes were stopped.

## The push after R-003, and its CI run

- **Push (D-004), 2026-12-22 09:27,** by commit ID: `b40fa5b..fc37311`, 10 commits.
  - The approved range ends at `66c6528`. The two commits after it change only coordination files:
    `8bd1c81` (this file) and `fc37311` (your status).
  - The checks before it: no secret pattern, as the only key-like values are the tests' fixed fake keys;
    no personal data; every author and committer is the noreply address; nothing from
    `docs/coordination/private/` or `.claude/`, and no `.env` file.
- **CI run 51057246605**, on `fc37311`, event `push`: **success** in 3 min 31 s.
  https://github.com/lucclaros/TicketFlow/actions/runs/51057246605

  | Job | Result | Time | Steps |
  |---|---|---|---|
  | backend | success | 1 min 49 s | format, Release build, tests, `dotnet ef database update`, no pending model changes |
  | frontend | success | 16 s | lint, typecheck, Vitest tests, build |
  | ai-service | success | 15 s | `uv sync`, `ruff check`, `ruff format --check`, `mypy`, `pytest`: the job's first run |
  | e2e | success | 1 min 24 s | database and passwords for the run, Playwright install, the journey |
  | containers | success | 52 s | Compose build with the new `.dockerignore` line, migrations, demo seed, application start |

  Every step passed. The steps that run only on failure, the Compose logs and the E2E trace upload,
  were skipped.
- **Read from GitHub's public API:** the run, its jobs and their steps. Job logs need an authenticated
  request, so I did not read them, and the table has no test counts. I did not take a token from Git
  Credential Manager to get them.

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

- **2026-12-22 09:31.** B-003 resolved by the user's sign-in. Committed your status (`fc37311`), pushed
  `b40fa5b..fc37311` by commit ID, and CI run 51057246605 passed, with the first `ai-service` job.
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
