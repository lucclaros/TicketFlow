# Supervisor status

Written by the supervisor. Updated 2026-12-25: R-028, the review of T-034.

## Return to the desktop PC (2026-12-25)

**Git.** The repository arrived at `D:\Proyectos\TicketFlow` intact: `feature/ticketflow-ai` at `55fe439`,
equal to `origin`; `main` at `88ca4a2`; `git fsck` clean; no stash; 13 modified and 16 untracked files, as
on the laptop. The supervisor's worktree was recreated at `55fe439`.

**The PC's previous copy,** `D:\Proyectos\TicketFlow-anterior`, holds nothing that is missing here:

- its local commit `ed00c7c` is an ancestor of `55fe439`, and every object it can reach is in this
  repository;
- of its 29 uncommitted files, 19 are identical to the version in `64bcb10` (T-010). The other ten are
  earlier versions: `64bcb10` has the later form of the eight in `ai-service/`, and later commits have the
  two coordination edits;
- its old worktree has no changes.

Nothing was merged or copied from it. The check ran `git fsck --lost-found` there, which wrote a list of
unreachable objects into its `.git/lost-found` and changed nothing else.

**Agents.** Messages work in both directions: the developer's session answered a check on 2026-12-25.

**PostgreSQL.** The server had stopped uncleanly on 2026-12-22, when Windows shut down. A cold copy of the
data folder was made first. The server then recovered by itself, and each database was dumped before any
change. All of it is in `D:\Tools\_backups\ticketflow-2026-12-25`.

| Database | Change |
|---|---|
| `ticketflow` | `setup-ai.sql`, then 4 migrations, up to `AddIngestionRules`. The 11 data tables kept their rows, by count and checksum: 24 tickets and 6 accounts |
| `ticketflow_test` | The same, by the tests |
| `ticketflow_e2e` | New. Its accounts used a password that was lost, so the old database was renamed to `ticketflow_e2e_before_20261225`, not dropped, and the role got a new password |

The entries that `pgpass.conf` and the user secrets already had are unchanged. The new ones are the three
AI roles, the E2E role and `ConnectionStrings:TicketFlowAiTest`.

**Checks at `55fe439`,** all real runs on this PC:

| Check | Result |
|---|---|
| .NET: format, Release build, tests, `has-pending-model-changes` | Clean; 0 warnings; 379/379; no pending changes |
| `ai-service`: ruff, format, mypy, unit tests | Clean; 309 passed |
| `ai-service`: database tests | On the default event loop, 8 or 9 of 11 fail when closing the connection (WinError 1236). On the selector loop, 11/11, twice (D-018 rule 6) |
| `web`: lint, typecheck, tests, build | Clean; 76/76; built |
| E2E with Chrome, on the new `ticketflow_e2e` | 1/1 |
| T-016's uncommitted code | It compiles, with 0 warnings. Its tests were not run, and it is not reviewed |
| Ollama 0.40.25: checksum, signature, a start without models | Match; valid; it finds the RX 6700 XT through Vulkan. Stopped afterwards. It created `%USERPROFILE%\.ollama` with its key pair (D-010 rule 2) |

**Not done:** no model was pulled and T-011's real run was not made. The demo accounts keep the password
they had, which is not stored on this PC.

The sections about the laptop below are kept as a record. Their `C:` paths are the laptop's.

## Move to the laptop (2026-12-22)

The repository arrived at `C:\Proyectos\TicketFlow` intact:

- branch `feature/ticketflow-ai` at `ed00c7c`, one commit ahead of `origin` (`b40fa5b`);
- `main` = `origin/main` = `88ca4a2`;
- `git fsck` clean, and no stash;
- the developer's uncommitted T-010 work (`ai-service/`, `.gitignore`) and the supervisor's two edits are
  preserved.

Tools installed per user, without administrator rights:

| Tool | Version | Location | Source and check |
|---|---|---|---|
| .NET SDK | 10.0.405 (ASP.NET Core 10.0.16) | `C:\Tools\dotnet` | Microsoft's signed `dotnet-install.ps1` |
| Node.js | 26.15.1 (npm 11.21.3) | `C:\Tools\node` | nodejs.org; SHA-256 checked |
| PostgreSQL | 18.7 | `C:\Tools\PostgreSQL18` | EDB binaries; SHA-256 checked |

The user's `PATH` includes these three tools and `DOTNET_ROOT`. Python 3.12.10, uv 0.14.0 and Git were
already installed.

The previous PC's databases were not copied. `ticketflow` held only `demo seed` data, and the test
databases are rebuilt by their runs. So the supervisor created a new cluster with new local passwords
(D-014), the roles and databases from `scripts/setup-database.sql` and `setup-e2e-database.sql`, and the
user secrets. Then it applied the 5 migrations and ran `demo seed`, which gave 6 accounts and 24 tickets,
as before.

Checks on the laptop, all real runs:

| Check | Result |
|---|---|
| `dotnet restore`, `format --verify-no-changes`, `build -c Release` | Clean, 0 warnings |
| `dotnet test -c Release` | 312/312, against the local PostgreSQL 18.7 |
| `database migrate` on the new `ticketflow`; `ef migrations has-pending-model-changes` | 5 applied; no changes |
| `web`: `npm ci`, lint, typecheck, test, build | Clean; 76/76; built |
| E2E with Playwright and Chrome, with the API and the web app started by it | 1/1, and ports 5080 and 5173 free afterwards |
| `ai-service`: `uv sync --frozen`, ruff, ruff format, mypy | The venv was rebuilt (Python 3.12.10); all clean |
| `ai-service`: pytest | Fails at collection on Starlette's `httpx` deprecation warning, as the developer reported. It is T-010's next fix, not a migration problem. |

**Incidents:**

- **Mark of the Web.** The files came from a zip, and carried Windows' downloaded-file mark, which blocked
  `dotnet tool restore`. The mark was removed (`Unblock-File`).
- **First E2E run.** It failed at the agent's sign-in, because an interrupted earlier run had seeded the
  demo accounts with another password. As `e2e/README.md` prescribes, `ticketflow_e2e`, which held
  fictitious data only, was recreated. The E2E password is now stable.
- **`pg_ctl start` hung** while its output was captured. Start PostgreSQL as D-014 shows.
- **The copied supervisor worktree** pointed to D:. It was moved to `C:\Tools\_scratch\supervisor` and
  replaced by a new one.

**pgvector** was rebuilt right after that move, in T-008: see "pgvector build".

**The E2E helper,** `C:\Tools\ticketflow\run-e2e.ps1` (D-014), takes an optional `-Repo` since R-004, so
it can run from the supervisor's worktree. Without it, it runs from `C:\Proyectos\TicketFlow`, as before.

**Not done, deliberately:**

- **Ollama:** T-011.
- **Docker:** not installed; Compose stays verified in CI.
- **gh CLI:** not needed to work. CI is checked through the web API or once gh is installed.

## Overall state

- **Phase 0:** approved, with R-001's findings folded into the docs (R-001, R-002). The work branch
  triggers CI and carries the MIT license.
- **The desktop PC (D-018):** the environment is restored and verified. pgvector 1.0.0 is installed on its
  PostgreSQL 18.7 (T-002).
- **The user (D-013):** delegated every decision to the supervisor, and is contacted only with the final
  report, once the project is finished and tested.
- **Milestone M1:**
  - T-010, the AI service skeleton, and T-007 are approved (R-003) and pushed. CI run 51057246605
    passed, with the first `ai-service` job.
  - T-012, the access tokens, is approved (R-004) and pushed. CI run 51062965078 passed.
  - T-011, the model layer and the smoke command, is approved (R-005) and pushed. CI run 51072851243
    passed. The helper's fixes R-005-1 and R-005-3 are checked. Its real run is measured (R-010, D-019).
  - T-014, pgvector, the `ai` schema and the AI service's role, is approved (R-006) and pushed. CI run
    51087773278 passed: its first run of the pgvector image, the setup steps and Compose's `setup-ai`.
  - T-013, the AI runs, is approved (R-007) and pushed, with its test fix R-007-1. CI run
    51136901592 passed.
  - T-015, the ingestion worker, is approved (R-008) and pushed. CI run 51147662257 passed, with
    the AI service's database tests in the backend job for the first time.
  - T-016, the knowledge-base API, is approved (R-009) and pushed at `e5cbf54`. CI run 51811583257 failed in
    one unit test, on Linux only (R-009-3). With the fix, at `fdeb65e`, CI run 51812920588 passed.
  - T-017, retrieval, is approved (R-011) and pushed at `bf39f6f`. CI run 51816022780 passed.
  - T-018, answers with sources, is approved (R-012) and pushed at `d83aec3`. CI run 51819061449 passed. The
    fixes for R-012-1 and R-012-2 are checked and pushed at `8d1b9d7`. CI run 51821619800 passed.
  - T-019, the full ticket analysis, and T-020, the Copilot panel, are approved (R-013, R-014). They are
    pushed at `b983dc7`. CI run 51824716636 passed. R-013's fixes are checked and
    pushed at `6fe83f7`. CI run 51825518970 passed.
  - T-021, internal notes, is approved (R-015) and pushed at `b42010e`. CI run 51826712525 passed.
  - T-022, action proposals, is approved (R-016) and pushed at `1726b27`. CI run 51829518675 passed.
  - T-023, the triage agent, is approved (R-017) and pushed at `f945c6d`. CI run 51833587184 passed.
  - T-024, the agent's UI, is approved (R-018) and pushed at `5a558c5`. CI run 51836460608 passed.
  - T-025, the AI metrics, is approved (R-019) and pushed at `2c670f0`. CI run 51838116276 passed.
  - T-026, the M1 check, is approved (R-020) and pushed at `fd98adb`. CI run 51839931521 passed, with the
    AI journey in the `e2e` job for the first time. **Milestone M1 is closed.**
  - T-027, the knowledge-base pages, is approved (R-021) and pushed at `293baf5`. CI run 51841811901
    passed.
  - T-028, similar tickets, is approved (R-022) and pushed at `529826c`. CI run 51846408446
    passed all five jobs.
  - T-029, publishing a resolved ticket, is approved (R-023) and pushed at `65597f3`. CI run
    51850045699 passed all five jobs.
  - T-030, the paid providers' adapters, tested with mocks only, is approved (R-024) and pushed at
    `2955284`. CI run 51854637712 passed all five jobs.
  - T-031, access tokens and the MCP server, is approved (R-025) and pushed at `650e66f`. CI run
    51859039397 passed all five jobs.
  - T-032, GitHub issues, is approved (R-026) and pushed at `8858061`. CI run 51865127215 passed all
    five jobs.
  - T-033, escalation notifications, is approved (R-027) and pushed at `5a6989b`. CI run 51870858815
    passed all five jobs.
  - T-034, the evaluation suite, is approved (R-028) and pushed at `a005562`. CI run 51878543475
    passed all five jobs.

## Last reviewed commit

`a005562` on `feature/ticketflow-ai`: R-028, range `5a6989b..a005562`.

## Approved

- R-000: the MVP baseline, `88ca4a2`.
- R-001: T-001 (the architecture and the plan) and T-004 (README note).
- R-002: T-003 (CI trigger), T-005 (R-001 folded in) and T-006 (MIT license).
- R-003: T-010 (the AI service skeleton) and T-007 (docs after the move), with T-003's record.
- R-004: T-012 (access tokens).
- R-005: T-011 (the model layer and the smoke command), with R-003's P3 findings. Its real run is
  still to come.
- R-006: T-014 (pgvector, the `ai` schema and the AI service's role).
- R-007: T-013 (the AI runs). R-007-1's fix is checked.
- R-008: T-015 (the ingestion worker).
- R-009: T-016 (the knowledge-base API and the demo documents).
- R-010: T-011's measurement, with R-010-1 fixed.
- R-011: T-017 (retrieval), with R-009-1 and R-009-2.
- R-012: T-018 (answers with sources), with R-011-1 and R-011-2. Its fixes are checked.
- R-013: T-019 (the full ticket analysis).
- R-014: T-020 (the Copilot panel).
- R-015: T-021 (internal notes).
- R-016: T-022 (action proposals). R-016-1 (P3) goes to T-024.
- R-017: T-023 (the triage agent). R-017-1's fix is checked.
- R-018: T-024 (the agent's UI).
- R-019: T-025 (the AI metrics).
- R-020: T-026 (the M1 check).
- R-021: T-027 (the knowledge-base pages).
- R-022: T-028 (similar tickets).
- R-023: T-029 (publishing a resolved ticket).
- R-024: T-030 (the paid providers' adapters, with mocks only).
- R-025: T-031 (access tokens and the MCP server).
- R-026: T-032 (GitHub issues).
- R-027: T-033 (escalation notifications).
- R-028: T-034 (the evaluation suite).

## Open problems

None blocks the work.

- **B-003, resolved.** The push waited for the user's one-time GitHub sign-in, because Git Credential
  Manager 3.1.0 had no account on the laptop.
  - The developer's dry run had prompts disabled, stopped at the credential prompt and sent nothing.
  - The user signed in at about 09:25.
  - The developer then pushed by commit ID, `b40fa5b..fc37311`: approved work and coordination files
    only. CI run 51057246605 passed, as the supervisor checked (see "Checks run by the supervisor").
- **Disk and memory on the laptop** (no longer in use, D-018):
  - C: had 53.8 GB free at 11:35, 51.5 GB at 15:11 and 49.8 GB at 16:17, down from about 74 GB in the
    morning. Windows grew the page file from 28 to 34.7 GB, because the user's applications hold most of
    the committed memory: about 20 GB in one of them. The agents' tools, repository and package caches
    total about 6.8 GB. D-014's thresholds are 10 and 15 GB.
  - Free RAM is the scarce resource: about 2 to 3 GB at 08:00, 0.8 to 1.4 GB at 11:35, 1.8 GB at
    15:11, and 0.8 GB at 16:17. So D-014's one-heavy-job rule matters.
  - B-002 and D-012 concerned the desktop PC.
- **asyncpg on Windows' default event loop** (D-018 rule 6): resolved in T-016, and checked. The local plugin
  is no longer needed.
- **Open findings:**
  - **R-028-1 (P3)**, Ollama's prompt cache in RAM, goes with T-037.
  - **R-027-1 (P3)** is fixed, and the supervisor checked the fix.
  - **R-026-1 (P3)** is fixed, and the supervisor checked the fix.
  - **R-024-1** to **R-024-3 (P3)** are fixed, and the supervisor checked the fixes.
  - **R-023-1 (P2)** and **R-023-2 (P3)** are fixed, and the supervisor checked the fixes.
  - **R-022-1 (P3)**, similar tickets between two languages, waits for T-034. **R-022-2 (P3)** is fixed and checked.
  - **R-021-1** and **R-021-2 (P3)** are fixed and checked. The cause of the failed journey is unknown.
  - **R-017-1 (P2)** is fixed, and the supervisor checked the fix.
  - **R-013-1 (P2)** to R-013-4 (P3) are fixed, and the supervisor checked the fixes.
  - **R-012-1 (P2)** and **R-012-2 (P3)** are fixed, and the supervisor checked the fixes.
  - **R-007-1 (P2)** is fixed in T-013's tests, and the supervisor checked the fix.
  - **R-005-1 (P2)** is fixed in the local helper, and the supervisor checked the fix.
  - R-001's P2 findings are acceptance criteria of T-022, T-023 and T-028. T-012, T-013 and T-014 met
    their own (R-004, R-007, R-006).
  - The P3 findings of R-001 to R-014 are criteria of their tasks too.
- **Known open items from stage 8:** listed in `DEVELOPER_STATUS.md`.

## Checks run by the supervisor

| Date | Check | Result |
|---|---|---|
| 2026-12-22 | `gh repo view`, `gh run list` | The repository is public and has no license. CI on `88ca4a2` passed. |
| 2026-12-22 | Environment survey (read-only) | See the list below. |
| 2026-12-22 03:50 | Disk and memory on C: (user warning) | 11.6 GB free on C:. `pagefile.sys` is 19.1 GB, and commit is 46.4/51.1 GB, mostly from the user's own applications. Agents' data on C: is about 0.2 GB. Rules in D-008. |
| 2026-12-22 | pgvector 1.0.0: its regression suite (`pg_regress`), on a throwaway instance on D: | 14/14 passed |
| 2026-12-22 | pgvector 1.0.0: a parallel HNSW build, and an error raised inside the extension | Passed; see "pgvector build (T-002)" |
| 2026-12-22 | pgvector 1.0.0 on the shared server: `CREATE EXTENSION` and a distance query in a scratch database, which was then dropped | Version 1.0.0, distance correct. The existing databases were not touched. |
| 2026-12-22 | R-001: range content, the docs' claims against the code, a personal-data scan | See R-001 in REVIEW_QUEUE |
| 2026-12-22 04:05 | Disk audit of C: (user warning) | 11.2 GB free. The two TicketFlow sessions hold about 0.2 GB: build temporary files and their logs. The package caches on C: are mostly older than this phase. Rules in D-010. |
| 2026-12-22 04:40 | R-002: the range read in full, `LICENSE` compared with GitHub's canonical text, diagram renders inspected, the push range scanned for secrets | See R-002 in REVIEW_QUEUE |
| 2026-12-22 04:40 | C: and memory | 9.99 GB free. The page file has 19.6 GB allocated and 4.1 GB in use. The commit limit is 51.1 GB, with 5.2 GB of headroom. Rules in D-012. |
| 2026-12-22 | First push (D-004): `gh run view 51000999315`, `git ls-remote` | CI on `feature/ticketflow-ai` at `b40fa5b`, push event: backend, frontend, e2e and containers all passed. `main` on GitHub is still `88ca4a2`. |
| 2026-12-22 07:00–07:50 | The move to the laptop: git, tools, database, builds, tests, E2E | All passed; see "Move to the laptop" |
| 2026-12-22 08:00 | T-008: pgvector 1.0.0 rebuilt on the laptop; its regression suite, a parallel HNSW build, the error path, and a scratch database on the shared server | 14/14; 2 workers; error handled; version 1.0.0 and the distance correct. See "pgvector build" |
| 2026-12-22 09:35 | The push after R-003: `git ls-remote`, and GitHub's API for run 51057246605 and its jobs | `feature/ticketflow-ai` is at `fc37311`, `main` at `88ca4a2`. The push event on `fc37311` succeeded. backend 109 s, frontend 16 s, `ai-service` 15 s (sync, ruff, format, mypy and pytest all passed), e2e 84 s, containers 52 s |
| 2026-12-22 09:15 | R-003: the range read in full; the `ai-service` checks as in CI; the real service on port 8095; `httpx2`'s provenance; licenses; the `setup-uv` pin; a personal-data and secret scan | Clean; 97/97; all the real checks passed. See R-003 in REVIEW_QUEUE |
| 2026-12-22 09:55 | R-004: the range read in full; format, the Release build, `dotnet test` and `has-pending-model-changes`, as in CI; the migration's SQL; the kind check on a temporary table; a personal-data and secret scan | Clean; 0 warnings; 321/321; no pending changes; the SQL only adds; the check accepts a personal token with a NULL name (R-004-1). Free RAM 1.8 to 2.1 GB. See R-004 in REVIEW_QUEUE |
| 2026-12-22 10:50 | The push after R-005: `git ls-remote`, and GitHub's API for run 51072851243 and its jobs. The helper's fixes: the diff, and the supervisor's two tree tests on the functions taken from the helper | `feature/ticketflow-ai` is at `2dfe05a`, `main` at `88ca4a2`. `2dfe05a` holds the supervisor's four files only. All five jobs passed: backend 118 s, frontend 19 s, `ai-service` 14 s, e2e 78 s, containers 53 s. Tree tests: the root exits first, 3 found; the root still runs, 3 found; nothing left running in either |
| 2026-12-22 10:40 | R-005: the range and the local helper read; the `ai-service` checks as in CI; Ollama's release, signature and settings; the models' manifests and license layers; `truststore`'s provenance; the helper's tree functions on a throwaway tree; a personal-data and secret scan | Clean; 224/224; everything matched the request. The tree functions miss the children once the root has exited (R-005-1). See R-005 in REVIEW_QUEUE |
| 2026-12-22 10:01 | The push after R-004: `git ls-remote`, and GitHub's API for run 51062965078 and its jobs | `feature/ticketflow-ai` is at `8f5cc46`, `main` at `88ca4a2`. `8f5cc46` holds the supervisor's three files only. The push event on `8f5cc46` succeeded: backend 165 s, frontend 14 s, `ai-service` 19 s, e2e 91 s, containers 57 s, every step passed |
| 2026-12-22 11:45 | R-006: the range read in full; format, the Release build, `dotnet test` and `has-pending-model-changes`, as in CI; the migration's SQL; the shared server's catalog, `ticketflow`'s rows and the server's log, read-only; the NuGet packages' signatures; a personal-data and secret scan | Clean; 0 warnings; 333/333; no pending changes; the catalog and the rows as the request says. See R-006 in REVIEW_QUEUE |
| 2026-12-22 11:57 | The push after R-006: `git ls-remote`, and GitHub's API for run 51087773278 and its jobs | `feature/ticketflow-ai` is at `1048be4`, `main` at `88ca4a2`. `1048be4` holds the supervisor's three files only, identical to what the supervisor wrote. The push event on `1048be4` succeeded: backend 108 s, frontend 17 s, `ai-service` 13 s, e2e 84 s, containers 64 s. The new steps ran and passed: the setup script twice with the catalog unchanged, the E2E role, and Compose's `setup-ai` before `migrate` |
| 2026-12-22 15:10 | R-007: the range read; format, the Release build, `dotnet test` and `has-pending-model-changes`, as in CI; the `ai-service` checks as in CI; the migration's SQL; the lifecycle check's expression and the stored runs, `ticketflow`'s rows and the E2E run's rows, read-only; a personal-data and secret scan; the failing test alone, with and without a queued run left over | Clean, except `dotnet test`: 372/373. The failure depends on the order (R-007-1): with one queued run left over, the test fails in 34.9 s, and with none it passes in 4.5 s. 0 warnings; no pending changes; 253/253; the rows as the request says. See R-007 in REVIEW_QUEUE |
| 2026-12-22 15:28 | R-007-1's fix: the diff read; format, the Release build, `dotnet test` and `has-pending-model-changes` at `c2b2097`; the three order-sensitive tests alone, each after a queued run that the supervisor seeded; a personal-data and secret scan of `a604e6f..c2b2097` | Clean; 0 warnings; 374/374; no pending changes. The three tests passed, and each leftover was deleted without a token. See R-007's follow-up in REVIEW_QUEUE |
| 2026-12-22 15:37 | The push after R-007: `git ls-remote`, and GitHub's API for run 51136901592 and its jobs | `feature/ticketflow-ai` is at `690c608`, `main` at `88ca4a2`. `690c608` holds the supervisor's three files only, identical to what the supervisor wrote. The push event on `690c608` succeeded: backend 132 s, frontend 17 s, `ai-service` 15 s, e2e 97 s, containers 53 s |
| 2026-12-22 16:15 | R-008: the range read; format, the Release build, `dotnet test` and `has-pending-model-changes`, as in CI; the `ai-service` checks as in CI, with the database tests on `ticketflow_test`; the migration's SQL; the shared server's privileges, grants, indexes and `ticketflow`'s rows, read-only; the new packages' licenses and PyPI provenance; setup-uv's inputs at its pin; two experiments with the worker's own code; a personal-data and secret scan | Clean; 0 warnings; 379/379; no pending changes; 309 passed and 11/11; the server as the request says. R-008-1's deadlock and R-008-2's failure were reproduced. See R-008 in REVIEW_QUEUE |
| 2026-12-22 16:28 | The push after R-008: `git ls-remote`, and GitHub's API for run 51147662257 and its jobs | `feature/ticketflow-ai` is at `55fe439`, `main` at `88ca4a2`. `55fe439` holds the supervisor's three files only, identical to what the supervisor wrote. The push event on `55fe439` succeeded: backend 131 s, frontend 20 s, `ai-service` 18 s, e2e 88 s, containers 54 s. The backend job's AI service database tests ran and passed |
| 2026-12-25 | R-009: the range read; the .NET and `ai-service` checks as in CI; E2E; the real API and worker on `ticketflow_e2e`; a personal-data and secret scan | Clean; 0 warnings; 400/400; 314 and 12/12; 1/1; the size limits, the upload race and the ingestion work. See R-009 in REVIEW_QUEUE |

Environment survey of the desktop PC (2026-12-22, before the move; the laptop is described in D-014):

- Python 3.12.0 is installed at `D:\Python`; uv is not installed.
- pgvector 1.0.0 is installed (T-002). Ollama is not installed.
- Visual Studio Community 2022 is installed but incomplete: no MSVC tools, no Windows SDK.
- Virtualization is disabled in the firmware, so there is no Docker and no WSL.
- Free space at 04:05: 11.2 GB on C:, 149.3 GB on D:, 99.2 GB on E:.
- 32 GB of RAM.

## pgvector build (T-002, rebuilt on the laptop in T-008)

**Result:** pgvector 1.0.0 is installed in the laptop's PostgreSQL 18.7, built with MinGW-w64 GCC 16.2.0
(D-009). T-008 repeated T-002's method without changes, and every check matched.

**On the desktop PC** (D-018), T-002's build is still installed. To rebuild it there, use the same steps with
`/d/Tools` and `D:\Tools`: the toolchain, the source and the build folder are in the same subfolders.

**Inputs:**

| Input | Location and check |
|---|---|
| Source | Tag `v1.0.0` of the official repository, commit `5ffa949`. GitHub's archive of it is in `C:\Tools\_downloads\pgvector`, and the commit the archive records matches the tag. Unpacked in `C:\Tools\_src\pgvector-1.0.0` |
| Toolchain | winlibs `x86_64-posix-seh-gcc-16.2.0-mingw-w64ucrt-14.0.0-r3`, in `C:\Tools\mingw64` (949 MB) |
| Archive | In `C:\Tools\_downloads\winlibs` (264 MB). SHA-256 `3c69305081e4a647144339a936244fcf7d3d9e558319e1ad7be2cd2886d4b6a1`, which matches the published checksum and T-002's |
| Build folder | `C:\Tools\_build\pgvector`: objects, logs, `cflags.txt`, `abi_check.c`, and the header overlay with its diff, `s_lock.diff` |

**Build** (Git Bash). After any replacement of the PostgreSQL binaries, run all of it again, then the
tests (D-009):

```bash
PG=/c/Tools/PostgreSQL18/pgsql; SRC=/c/Tools/_src/pgvector-1.0.0
OUT=/c/Tools/_build/pgvector; OV=$OUT/include-overlay
export PATH=/c/Tools/mingw64/bin:$PATH
# The header overlay: a copy of the server's s_lock.h with four edits marked "overlay"
mkdir -p $OV/storage $OUT/obj; cp $PG/include/server/storage/s_lock.h $OV/storage/s_lock.h
sed -i 's|^#if defined(__GNUC__) \|\| defined(__INTEL_COMPILER)$|#if (defined(__GNUC__) \|\| defined(__INTEL_COMPILER)) \&\& !defined(__MINGW64__) /* overlay: MinGW uses the MSVC definitions below */|' $OV/storage/s_lock.h
sed -i 's|^#ifdef _MSC_VER$|#if defined(_MSC_VER) \|\| defined(__MINGW64__) /* overlay: match the MSVC-built server */\n#include <intrin.h>|' $OV/storage/s_lock.h
sed -i 's|^static __forceinline void$|static inline void /* overlay: MinGW __forceinline already carries a storage class */|' $OV/storage/s_lock.h
CFLAGS="$(cat $OUT/cflags.txt)"
gcc $CFLAGS -c $OUT/abi_check.c -o $OUT/abi_check.o   # fails unless the ABI matches the server
for f in $SRC/src/*.c; do gcc $CFLAGS -c "$f" -o "$OUT/obj/$(basename "${f%.c}").o"; done
gcc -shared -o $OUT/vector.dll $OUT/obj/*.o $PG/lib/postgres.lib -static-libgcc \
    -Wl,--no-insert-timestamp -Wl,--disable-auto-import -Wl,--disable-runtime-pseudo-reloc
cp $SRC/sql/vector.sql $OUT/vector--1.0.0.sql
```

`cflags.txt` holds pgvector's GCC flags, the three ABI defines below and, first among the include
folders, the overlay:

```text
-O2 -Wall -Wno-unknown-pragmas -Wmissing-prototypes -Wpointer-arith -Wdeclaration-after-statement -Werror=vla -Wendif-labels -Wmissing-format-attribute -Wimplicit-fallthrough=3 -Wcast-function-type -Wformat-security -fno-strict-aliasing -fwrapv -fexcess-precision=standard -ftree-vectorize -fassociative-math -fno-signed-zeros -fno-trapping-math -ffp-contract=fast -DPG_C_PRINTF_ATTRIBUTE=gnu_printf -Dpg_strtof=strtof -DHAVE_X86_64_POPCNTQ -I/c/Tools/_build/pgvector/include-overlay -I/c/Tools/PostgreSQL18/pgsql/include/server/port/win32 -I/c/Tools/PostgreSQL18/pgsql/include/server -I/c/Tools/PostgreSQL18/pgsql/include
```

`abi_check.c` stops the build if the two ABI points that crashed or could corrupt memory do not match:

```c
#include "postgres.h"
#include "storage/spin.h"
#include "port/pg_bitutils.h"
_Static_assert(sizeof(slock_t) == 4, "slock_t must be LONG like the MSVC server");
#ifndef TRY_POPCNT_X86_64
#error "TRY_POPCNT_X86_64 must match the MSVC server"
#endif
```

The compile gives 21 objects and 3 `-Wpointer-sign` warnings. pgvector passes `unsigned int` arrays to
`__cpuid` and `__cpuidex`, and MinGW declares those with `int`. The bits are the same, so the behavior
does not change.

**Matching the ABI of the MSVC-built server:**

| Setting | Why |
|---|---|
| `-DPG_C_PRINTF_ATTRIBUTE=gnu_printf` | The MSVC-built `pg_config.h` doesn't define it, and GCC needs it for PostgreSQL's format attributes. |
| `-Dpg_strtof=strtof` | Under MinGW, PostgreSQL's headers redirect `strtof` to `pg_strtof`, which the MSVC-built server doesn't export. |
| `-DHAVE_X86_64_POPCNTQ` | The server exports `pg_popcount64` and its relatives as function pointers only under `_MSC_VER`. Without this define, the code calls them as functions, and `CREATE EXTENSION` crashed the backend: "32 bit pseudo relocation out of range", `0xC0000409`. |
| Header overlay, `include-overlay/storage/s_lock.h` | A copy of the server's header with four edits marked `overlay`. MinGW skips the GCC spinlock (line 96) and takes the MSVC one (line 615, plus `#include <intrin.h>`): `slock_t` is a `LONG` with `InterlockedCompareExchange`, as in the server. Two `static __forceinline` become `static inline`. Spinlocks live in shared memory, which the HNSW parallel build uses, so both sides must agree. |
| `--disable-auto-import --disable-runtime-pseudo-reloc` | Any other data import that doesn't match fails at link time instead of crashing at run time. |

**Installed files** (to uninstall, delete exactly these), all under `C:\Tools\PostgreSQL18\pgsql`:

- `lib\vector.dll`: 304,552 bytes, as in T-002. Its imports are only `KERNEL32`, the `api-ms-win-crt-*`
  UCRT DLLs and `postgres.exe`.
- `share\extension\vector.control` and 43 `vector--*.sql` scripts.
- `include\server\extension\vector\halfvec.h`, `sparsevec.h` and `vector.h`.

They were copied this way:

```bash
cp $OUT/vector.dll $PG/lib/
cp $SRC/vector.control $PG/share/extension/
cp $SRC/sql/vector--*--*.sql $OUT/vector--1.0.0.sql $PG/share/extension/
mkdir -p $PG/include/server/extension/vector
cp $SRC/src/halfvec.h $SRC/src/sparsevec.h $SRC/src/vector.h $PG/include/server/extension/vector/
```

**Tests.** These are T-008's results on the laptop. T-002 ran the same tests on the desktop PC.

1. **Regression suite.** pgvector's own suite ran with `pg_regress` on a throwaway instance on port 5433.
   It started in the output folder, `regress`, as the `copy` test needs: 14/14 passed.
2. **Parallel build and error path.** `parallel_check.sql` ran on a throwaway instance on port 5433, with
   50,000 vectors of 64 dimensions:
   - The HNSW build reported `using 2 parallel workers`. The leader processed 17,334 tuples, and the
     workers 16,389 and 16,277: 50,000 in all.
   - A query used `Index Scan using items_hnsw`, and the nearest neighbor of item 1 was item 1.
   - A dimension mismatch raised `ERROR: different vector dimensions 2 and 3`, and the session stayed
     connected. So an error raised inside the DLL is handled.
   - The server log showed no problems.
3. **Shared server, port 5432.** In the scratch database `pgvector_smoke`:
   - `CREATE EXTENSION vector` gave version 1.0.0.
   - `'[1,2,3]' <=> '[1,2,4]'` returned 0.00853986601633272, the correct cosine distance.
   - The database was then dropped. `postgres`, `ticketflow`, `ticketflow_e2e` and `ticketflow_test` were
     not touched, and the server log shows no problems.

**Cleanup:** the throwaway instances were stopped and deleted. The compiler, the source and the archives
stay under `C:\Tools` for the next rebuild.

## Decisions

D-001 to D-020 are in `DECISIONS.md`. New today:

- D-009: pgvector built with MinGW-w64.
- D-010: temporary files and caches on D:, and Ollama within a run.
- D-011: the MIT license, chosen by the user.
- D-012: resource thresholds by kind of work.
- D-013: the user delegates decisions until the project is finished.
- D-014: the move to the laptop, with its paths and rules.
- D-015: Ollama's memory gate counts the laptop's RAM, with the model on the GPU.
- D-016: local models must allow commercial use, so `qwen2.5:3b` is out and `qwen3:1.7b` is measured first.
- D-017: the chat model is judged on the cases it gets right, in its better mode.
- D-018 (2026-12-25): the return to the desktop PC, with its paths and rules.
- D-019 (2026-12-25): the local models, native tool calling first, and the 3.7 GB gate.
- D-020 (2026-12-25): two loaded models are allowed, with a 4.7 GB gate.
- D-021 (2026-12-25): a second embedding model, only to compare it.
- D-022 (2026-12-25): it will replace the first one, in T-036.

## Next actions

1. **Developer:**
   1. T-035.
2. **Supervisor:** review each request, and check CI after each push.

## User action required

None now (D-013).

**For the final report:**

1. Merge the finished work into `main`, which also brings the license to it: a proposal (D-004, D-011,
   D-013).
2. Anything that needed the user's authority and was left out:
   - a real GitHub run, which needs a token;
   - paid providers, which need keys;
   - a deployment.
3. Real runs with Ollama that the memory headroom did not allow, if any.
4. Docker Desktop is optional: it needs virtualization enabled in the desktop PC's firmware, administrator
   rights and the user's decision. Compose is verified in CI.
