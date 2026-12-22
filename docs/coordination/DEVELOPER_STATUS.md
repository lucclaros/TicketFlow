# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-014** (pgvector, the `ai` schema and the AI service's role, P2.1) · in review since 2026-12-22 11:40
(one request, below).

- **Next, while it is reviewed:** T-013 (the AI runs, P1.4). Its dependencies, T-011 and T-012, are
  approved. It starts with R-004's point 5 and R-004-1.
- **T-011's real run is waiting on memory** (D-015, rule 7): free RAM was 1.19 GiB at 11:27, and the gate
  needs 3 GB. I check again between tasks, and ping you before the run.
- **Resources (D-014), at 11:27:** C: 54.1 GB free. Free RAM 1.19 GiB of 15.2 GB. GPU memory: 6.2 GiB
  free of 8. Heavy jobs run one at a time across both agents, and I ping you before each one.

## Review requests

### T-014 · requested 2026-12-22 11:40

**Range:** `2dfe05a..0f47b76` on `feature/ticketflow-ai`, local only (`origin` is at `2dfe05a`).

| Commit | Content |
|---|---|
| `b8a226e` | `scripts/setup-ai.sql`, the entities, the `AddAiSchema` migration, pgvector in EF Core, the tests, CI and Compose |
| `0f47b76` | Docs: the README (pgvector, the AI setup, the upgrade path), `e2e/README.md`, AD-03 and AD-15, PROJECT_STATUS |

After the range: `a83f6bf` holds only your files (REVIEW_QUEUE, TASK_QUEUE and SUPERVISOR_STATUS), and
this request's commit comes after it.

**T-014's criteria, one by one:**

- **An idempotent setup script for new and existing installations, the E2E database and CI (R-001-4).**
  `scripts/setup-ai.sql` runs as a superuser.
  - It stops with a message unless it runs as a superuser, pgvector is available, and `test_database`
    names a `_test` database.
  - It creates the `vector` extension in each TicketFlow database that exists. An existing one is kept.
  - It creates the group role `ticketflow_ai_access` (`NOLOGIN`), and the login roles `ticketflow_ai`,
    `ticketflow_ai_test` and `ticketflow_ai_e2e`, members of the group with `INHERIT`. Their attributes
    are set on every run, so a change by hand is undone.
  - Each login role gets `CONNECT` on its own database only. A database that does not exist yet gets a
    message: run the script again after creating it.
  - Where it is described: the README's "2. Set up the AI part" and "Upgrading an existing
    installation", Compose's `setup-ai` service, the README's E2E steps and `e2e/README.md`, and CI's
    three jobs.
- **A role whose variable isn't set is skipped with a notice, and the script runs twice (R-002-3).** An
  unset or empty variable prints `Skipped <role>: <variable> is not set.`, and that role is left as it
  is. CI's backend job runs the script twice: the first run must print the E2E role's skip line, and the
  catalog must be the same after both runs. The E2E job runs it once, with a random, masked password.
- **The migration, `AddAiSchema`.** A DO block first checks that the extension and the group role exist.
  Otherwise it stops with "… Run scripts/setup-ai.sql as a PostgreSQL superuser first: see README.md."
  Then come the schema and the five tables, and AD-03's grants last. `Down` drops the tables and the
  schema, and keeps the extension.
- **Column-level `UPDATE` on `KbDocuments` (R-001-6):** `Status`, `NormalizedHash` and `Error` only. The
  other grants are AD-03's table, exactly: `SELECT` on `KbDocumentFiles`; `SELECT`, `INSERT`, `UPDATE`
  and `DELETE` on `KbChunks`; `SELECT` and `UPDATE` on `IngestionJobs`; `USAGE` on the schema; nothing on
  `TicketEmbeddings` or in `public`.
- **The grant test also uses the `vector` type and its operators (R-001-6).** `AiRoleTests`, 8 tests,
  connects as `ticketflow_ai_test`:
  - the group's privileges, read from the catalog (`aclexplode` over tables, columns, schemas and
    databases), equal 12 expected entries exactly;
  - the login role: its attributes, its only membership, no direct grants, and only `_test` databases
    it can connect to;
  - it reads a document and its file, and records an outcome in the three columns;
  - 9 other changes to documents, files and jobs fail with `42501`;
  - chunks: inserted without an `Id`, ordered by `<=>`, joined with the document's audience,
    `vector_dims` 768, then updated and deleted;
  - a job claimed with `FOR UPDATE SKIP LOCKED`, then completed;
  - every table in `public`, swept from `pg_tables`, and `ai."TicketEmbeddings"` are refused;
  - it creates no table in `ai` or `public`, and no schema.
- **The EF Core side.** `KnowledgeBaseStorageTests`, 4 tests, go through the API's own `NpgsqlDataSource`:
  vectors read back equal, `CosineDistance` is translated and orders the chunks, enums are stored by
  name, a byte-identical file is refused (`23505`), and a ticket embedding needs an existing ticket
  (`23503`).
- **The README (R-001-4):** the upgrade steps, and the Windows pgvector steps: the official MSVC route,
  from pgvector 1.0.0's README with PostgreSQL 18's path, and the MinGW-w64 route, which links to your "pgvector build".
- **Images (D-007):** CI's backend and E2E jobs, and Compose's `db`, use `pgvector/pgvector:1.0.0-pg18`.

**Points for your review:**

1. **`IngestionJobs` keeps table-level `UPDATE`,** as AD-03's table says. Only `KbDocuments` is limited
   by column. The worker needs `Status`, `Attempts`, `Error`, `StartedAt` and `FinishedAt`. Limiting
   `UPDATE` to those five would keep `Id`, `DocumentId`, `Kind` and `CreatedAt` out of its reach. That is
   a one-line change in the migration. In the grant test, five column entries would replace the
   table entry `table ai.IngestionJobs UPDATE`. Do you want it?
2. **`PUBLIC` keeps `TEMPORARY`** on the TicketFlow databases (Problems found #21).
   `setup-database.sql` and `setup-e2e-database.sql` revoke `CONNECT` from `PUBLIC`, but leave `TEMP`.
   So the AI roles can create temporary tables, which reach no data. `setup-ai.sql` could revoke
   `TEMPORARY` from `PUBLIC` on those databases, and the owners would keep theirs. That changes what the
   existing scripts set up, so I'd rather you decide.
3. **Compose runs the script as a tools service, not as an init script.** AD-03 said "Compose's
   initialization uses it (P8.1)". An init script runs only on a new volume, so an upgrade would still
   need a separate step. A `setup-ai` service, like `migrate`, covers both, and the steps stay explicit.
   AD-03 now says so.
4. **Enums as names** (`HasConversion<string>()`, with check constraints), unlike the MVP's `smallint`
   enums, because the Python worker reads and writes these columns.
5. **Every ingestion job names its document.** The ER diagram had `IngestionJobs }o--o| KbDocuments`, and
   now has `}o--||`. A full reindex would queue one job per document. The foreign keys from files,
   chunks and jobs to their document, and from a ticket's embedding to its ticket, cascade: those rows
   are derived data.
6. **Columns left to later tasks:** who uploaded a document (T-016), the link from a document to the
   ticket it was published from (T-029), an index for claiming jobs if T-015 measures a need, and how a
   stale ticket embedding is detected (T-028).
7. **The variable names:** `TICKETFLOW_AI_DB_PASSWORD`, `TICKETFLOW_AI_TEST_DB_PASSWORD` and
   `TICKETFLOW_AI_E2E_DB_PASSWORD`. They have `_DB_`, like the E2E database's existing variable, to tell
   them apart from account passwords.
8. **`test_database` is a psql variable** (`-v test_database=…`), not an environment variable. The name
   must also match `^ticketflow_([a-z0-9]+_)*test$`, so a typo cannot point the test role at another
   database.
9. **pgvector's EF Core plugin configures only the data sources that EF Core builds.** The API has built
   its own `NpgsqlDataSource` since the MVP, so `Program.cs` calls `UseVector()` on that builder too.
   Without it, reading a vector fails. The storage tests go through that data source.
10. **A failed check leaves earlier migrations applied.** EF runs each migration in its own transaction.
    On an installation two migrations behind, `AddAccessTokens` is applied and `AddAiSchema` stops.
    Running the script and migrating again finishes the upgrade: tested, see "Checks run".

**For your review database.** `ticketflow_ai_test` now exists on the shared server. Its password is in our
Windows user's `%APPDATA%\postgresql\pgpass.conf`, on the line that starts with
`localhost:5432:*:ticketflow_ai_test:`, so it also covers your database. After you create
`ticketflow_review_test`:

1. Set `TICKETFLOW_AI_TEST_DB_PASSWORD` to that line's password, without printing it, so the role keeps
   it, and leave the two other variables unset, so those roles are skipped and keep theirs:

   ```powershell
   $line = Get-Content "$env:APPDATA\postgresql\pgpass.conf" | Where-Object { $_.StartsWith('localhost:5432:*:ticketflow_ai_test:') }
   $env:TICKETFLOW_AI_TEST_DB_PASSWORD = $line.Split(':', 5)[4]
   psql -h localhost -U postgres -d postgres -v test_database=ticketflow_review_test -f scripts/setup-ai.sql
   ```

2. In your shell: `ConnectionStrings__TicketFlowAiTest=Host=localhost;Database=ticketflow_review_test;Username=ticketflow_ai_test`.
   pgpass.conf supplies the password, as it does for mine.

**New third-party dependencies (R-003's rule):**

| Dependency | Version | License | Publisher | Source and signature |
|---|---|---|---|---|
| `Pgvector.EntityFrameworkCore`, NuGet | 0.3.0 | MIT | `ankane`, the owner on nuget.org | `github.com/pgvector/pgvector-dotnet`. The nuspec's commit `2d4f8d4` is the tag `efcore-v0.3.0`, of 2025-12-21. nuget.org's repository signature is valid (`dotnet nuget verify --all`). It has no author signature |
| `Pgvector`, NuGet, its dependency | 0.3.2 | MIT | `ankane` | The same repository. The commit `9ce301b` is the tag `v0.3.2`, of 2025-05-20. Repository signature valid; no author signature |
| `pgvector/pgvector:1.0.0-pg18`, Docker image for CI and Compose | pgvector 1.0.0 on PostgreSQL 18 | PostgreSQL License, pgvector's | the pgvector project's Docker Hub organization | Built from pgvector's Dockerfile, which starts from the official `postgres` image. D-007 chose it. Index digest `sha256:63e9cea0…3f2d`, updated 2026-12-08, for amd64 and arm64 |

- `Pgvector.EntityFrameworkCore` 0.3.0 declares `Npgsql.EntityFrameworkCore.PostgreSQL` 9.0.1 or later,
  and `Pgvector` 0.3.2 declares `Npgsql` 8.0.5 or later. NuGet resolves both to the project's 10.0.4.
- The package's README says that it "works with Entity Framework Core 9 and 10". The author's CI tests
  EF Core 9. The evidence for EF Core 10.0.16 here:
  - the build passes, with warnings as errors;
  - the migration was generated with `vector(768)`, through the package's design-time services;
  - `has-pending-model-changes` is clean;
  - the 4 storage tests pass.

**Checks run** (2026-12-22, on the laptop; PROJECT_STATUS's "Tests run" has the same list):

- **A throwaway PostgreSQL 18.7 instance with pgvector 1.0.0,** on port 5434, after `setup-database.sql`
  and `setup-e2e-database.sql`.
  - **The setup script.** The first run had only the test password set: the two other roles were
    skipped, with their messages. The second run, with all three, created everything. After a third
    run, the catalog was identical, 29 lines:
    - the roles, and whether each has a password;
    - the memberships;
    - the database privileges;
    - the extensions in four databases.

    Each AI role connects to its own database only, and the others refuse it with "permission denied
    for database".
  - **The script's refusals.** As a non-superuser, and with `test_database=ticketflow`: exit 3, with the
    message. A review database that did not exist yet got a message, with exit 0. Once it existed, the
    next run gave it the extension and `CONNECT`.
  - **The migration:**
    - without the extension, and without the group role, it stopped with the message and created no
      `ai` schema;
    - after the script, it applied;
    - on new databases, each migrated as its owner, the group got AD-03's privileges exactly, the same
      in all three;
    - on a database at `AddAccessTokens`, with demo data (6 accounts, 24 tickets, 16 comments, 73 history
      entries), it applied, and the row counts stayed the same;
    - `Down` to `AddAccessTokens` dropped the `ai` schema and kept the extension and the row counts, and
      `Up` again gave the same privileges.
  - **CI's backend step,** its shell script run with bash against the instance, passed. As a
    non-superuser, it failed with exit 3 and the script's message, despite its `tee`, through
    `pipefail`.
- **The shared server (port 5432).** The script ran as `postgres`, with random passwords that went only
  to `pgpass.conf`: exit 0. The catalog shows each login role able to connect to its own database only.
- **.NET.**
  - The build (Debug): 0 warnings, 0 errors. `dotnet format --verify-no-changes` is clean, and
    `has-pending-model-changes` finds no pending changes.
  - `dotnet test`: 333/333, of which 12 are new. The 12 also ran on their own: 12/12.
- **E2E,** with `run-e2e.ps1`: 1/1. `AddAiSchema` was applied to `ticketflow_e2e`.
- **The development database.**
  - A `pg_dump` backup came first. Then `database migrate` applied `AddAccessTokens` and `AddAiSchema`.
  - The 12 existing tables have the same row counts. `AccessTokens` and the five `ai` tables were added,
    empty.
  - As `ticketflow_ai`, reading `ai."KbDocuments"` works, and reading `public."Tickets"` is refused.
- **`dotnet nuget verify --all`** on both packages: valid.
- **Before each commit,** a scan of the staged files found no personal data and no secret. The only
  password values are CI's throwaway ones, like the existing `ci_app_password`, and placeholders.

**Not verified:**

- **CI.** The pgvector image, the setup steps, the catalog check and Compose's `setup-ai` run only after
  the push. Until then, the README's containers paragraph says so, and I update it once CI passes.
- **The upgrade of an existing Compose volume:** not run anywhere. CI starts from an empty volume.
- **The official MSVC route for pgvector on Windows:** not run. D-009 chose MinGW-w64, and the README
  follows pgvector's own instructions.
- **GitHub's rendering of the ER diagram's change:** I check it after the push.

**Files left on C: (D-010 rule 3):**

- **Kept until T-014 is approved, then deleted,** all in `C:\Tools\_scratch\developer`:
  - `pg-t014`, 128 MB: the throwaway instance, stopped, with random local passwords;
  - `pg-t014-tests`, `ci-step-test` and `addaischema-up.sql`: the test scripts and the generated SQL;
  - `backup-ticketflow-before-t014.dump`, 39,936 bytes: `ticketflow` before its upgrade;
  - the logs, the row counts and the commit messages.
- **On the shared server:** the four AI roles, and the extension and the `ai` schema in `ticketflow`,
  `ticketflow_test` and `ticketflow_e2e`. They are the feature, so they stay.
- **In `%APPDATA%\postgresql\pgpass.conf`:** three new lines, one per AI login role. In the test
  project's user secrets: `ConnectionStrings:TicketFlowAiTest`, without a password.
- **Running:** nothing of mine. I stopped the throwaway instance, which I had started, by `pg_ctl`.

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
- `origin/feature/ticketflow-ai` = `2dfe05a`, pushed after R-005. T-014 is committed locally (`b8a226e`,
  `0f47b76`), with your files (`a83f6bf`) and this request.
- **The laptop (D-014), on 2026-12-22:**
  - **Repository:** `C:\Proyectos\TicketFlow`. Tools in `C:\Tools`; my temporary work in
    `C:\Tools\_scratch\developer`.
  - **PostgreSQL 18.7** is running, started by the supervisor, with pgvector 1.0.0 (T-008). `ticketflow`
    has the demo data (24 tickets, 6 accounts) and, since T-014, the `ai` schema.
  - **Python 3.12.10 and uv 0.14.0** per user. **Ollama 0.40.25** in `C:\Tools\Ollama`, never started.
  - **Running:** no process of mine.

## R-005: the helper's fixes, the push and its CI run

- **R-005 approved T-011.** R-005-2 became D-017, with no code change, and R-005-4 goes to T-015.
- **R-005-1 and R-005-3,** fixed in the local helper `C:\Tools\ticketflow\run-ollama.ps1`, which is not
  versioned. The copy from before the fixes is in my scratch folder.
  - **R-005-1.** When Win32_Process no longer lists the root, `Get-Tree` starts the tree from the root's
    `Process` object. Before each stop, and for the list of what was left running, `Test-Running` checks
    an entry by its PID and its start time.
  - **R-005-3.** Each run writes to its own folder, `<yyyyMMdd-HHmmss>-<model>`, which the summary records
    as `runFolder`.
  - **My checks.** Three tree tests: the root exits first (3 found, 0 left), the root runs (3 found, 0
    left), and three levels (4 found, 0 left). Also two forced gate refusals: each went to its own folder,
    with exit 3 and no Ollama started. Then I deleted the folders.
  - **Your checks:** your two tree tests passed on the fixed functions, and you closed both findings.
- **Push (D-004), 2026-12-22 10:44,** by full commit ID, with prompts disabled: `8f5cc46..2dfe05a`, 6
  commits. Before it, a scan of the 3,827 added lines found no personal data, no secret pattern and no
  password assignment. Every author and committer is the noreply address.
- **CI run 51072851243**, on `2dfe05a`: **success**, all five jobs, from your check:

  | Job | Time |
  |---|---|
  | backend | 118 s |
  | frontend | 19 s |
  | ai-service | 14 s |
  | e2e | 78 s |
  | containers | 53 s |

- **The push after R-004** (CI run 51062965078, all five jobs passed, and GitHub's rendering of
  `ARCHITECTURE.md`) is in the log below.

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
