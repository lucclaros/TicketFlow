# Task queue

Written by the supervisor. The developer reports progress in `DEVELOPER_STATUS.md`, and the supervisor
updates the status here after each review.

Status: `todo` · `in-progress` · `in-review` · `changes-requested` · `approved` · `blocked`.
Priority: `high` · `normal` · `low`.

## T-001 — Phase 0: audit and implementation plan

- **Owner:** Developer · **Priority:** high · **Status:** todo · **Depends on:** none
- **Description:** Audit the repository and the environment, then propose the architecture and task plan
  for TicketFlow AI (master prompt §18, phase 0). This task includes no product code.
- **Acceptance criteria:**
  1. `feature/ticketflow-ai` exists, created from `main` at `88ca4a2`, and `DEVELOPER_STATUS.md` has
     moved to `docs/coordination/`.
  2. The existing checks have run and their real results are recorded: backend build and tests, frontend
     lint, typecheck, tests and build, and the pending-model-changes check. Run E2E as well if the ports
     are free.
  3. `docs/PROJECT_STATUS.md` has the fields listed in master prompt §19, and `docs/ARCHITECTURE.md`
     describes the target architecture, with Mermaid diagrams.
  4. The plan decides and justifies at least the following points:
     - **Authorization.** The .NET backend remains the only authority on permissions. Explain how the AI
       service reaches ticket data and tools: through the API, with the human user's identity and the same
       visibility rule as the list and detail views. Explain how the services authenticate each other, and
       how the model never receives data its user could not see.
     - **Schema.** One owner for the schema and the migrations, and database roles with least privilege
       for the AI service.
     - **Who uses the AI.** Which AI features are staff-only. Proposed default: all of them in v1, and a
       requester sees AI output only when an agent sends it as a normal comment.
     - **Internal notes**, which `add_internal_note` needs: the data model, and invisibility to requesters
       everywhere (conversation, timeline, history, search, dashboard and AI output).
     - **Resolved tickets in the knowledge base.** Only after explicit staff approval, with the
       requester's personal data removed, and retrievable by staff only.
     - **Human in the loop.** A proposed action is bound to its ticket and to the version that was read.
       Each approval is used once. The backend validates again with the existing rules (transitions,
       version, 409), and a ticket that has changed means the action is proposed again.
     - **Prompt injection.** Ticket and document text is treated as data. Tools are allowed by role, never
       by model output, and outputs are validated against schemas.
     - **LLM layer.** A provider abstraction with a fake provider for tests and Ollama for real local runs
       (D-003), plus timeouts, retries and token and latency logging. Paid providers are tested with mocks
       only.
     - **Retrieval.** The embedding model and its dimension, the chunking strategy, a pgvector index
       justified by the expected data volume, and when hybrid search or reranking would be evaluated (only
       once evaluation data exists).
     - **MCP.** The SDK, read-only tools first, and how an MCP client authenticates as a real TicketFlow
       user.
     - **First external integration.** Recommended: GitHub Issues, with a demo mode and a fake server for
       tests. A real run needs a token that the user creates.
     - **Evaluation.** A synthetic dataset that is clearly labeled as such, and metrics from real runs only.
     - **Environment.** The Python version and how its packages are installed on D:. Development stays
       native on Windows, with Compose and pgvector verified in CI. Explain how CI runs for the work branch.
  5. A task breakdown for phases 1 to 8 with acceptance criteria, ordered so that the end-to-end flow of
     master prompt §20 works first. Machine learning (§11) comes last and is optional.
  6. A review request in DEVELOPER_STATUS, followed by a ping.
- **Ref:** none · **Tests:** none · **Pending fixes:** none

## T-002 — Build and install pgvector on the local PostgreSQL 18

- **Owner:** Supervisor · **Priority:** high · **Status:** blocked (user action) · **Depends on:** none
- **Description:** Implements D-002. Build pgvector against `D:\Tools\PostgreSQL18\pgsql` with a portable
  MSVC toolchain on D:, without installing anything on C: and without UAC.
- **Acceptance criteria:** `CREATE EXTENSION vector` and a distance query work in a scratch database,
  which is then dropped. The version, the toolchain and the steps are recorded in SUPERVISOR_STATUS so the
  developer can document them. The existing databases are left untouched.
- **Progress:**
  - The pgvector 1.0.0 source is in `D:\Tools\_src\pgvector-1.0.0` (D-007).
  - The supervisor read `D:\Tools\_src\portable-msvc\portable-msvc.py` in full. It downloads Microsoft's
    official Visual Studio 2022 packages, checks the SHA-256 of each one and extracts them into
    `D:\Tools\MSVC\msvc`.
  - Blocked: running the script requires accepting the Visual Studio Build Tools license. Auto mode blocks
    an agent from accepting it for the user, even with the user's approval in chat. Once
    `D:\Tools\MSVC\msvc\setup_x64.bat` exists, the supervisor builds pgvector with
    `nmake /F Makefile.win`, using `PGROOT=D:\Tools\PostgreSQL18\pgsql`.
  - Alternative, pending the user's approval of the blocked step: build with MinGW-w64 GCC (GPL, portable,
    no license to accept). The zip `winlibs-x86_64-posix-seh-gcc-16.2.0-mingw-w64ucrt-14.0.0-r3.zip` is in
    `D:\Tools\_src\winlibs-zip`; its SHA-256 matches the published checksum. Auto mode blocked the step that
    extracts it into `D:\Tools\mingw64`.
  - Checked and ruled out: StackBuilder offers no pgvector, and the PostGIS 3.7 bundle for PG 18 (in
    `D:\Tools\_src\postgis-bundle-zip`, removable) does not include it.
  - Whichever toolchain is used, acceptance needs more than `CREATE EXTENSION`: pgvector's own regression
    tests, and an error raised inside the extension (for example a dimension mismatch), which proves that
    error handling across the DLL boundary works.
- **Developer impact:** none for T-001. Phase 2 code can still be verified in CI with the
  `pgvector/pgvector` image until the extension is available locally.
- **Ref:** none · **Tests:** none · **Pending fixes:** none

## T-003 — CI for the work branch

- **Owner:** Developer · **Priority:** normal · **Status:** todo · **Depends on:** T-001
- **Description:** `.github/workflows/ci.yml` runs only on pushes to `main` and on pull requests, but D-004
  needs it to run on pushes to `feature/ticketflow-ai`.
- **Acceptance criteria:** The workflow triggers on pushes to the work branch. The first push happens after
  the first approved block, and its run link and job results are recorded in DEVELOPER_STATUS.
- **Ref:** none · **Tests:** none · **Pending fixes:** none

## T-004 — README: PostgreSQL crash recovery after a reboot

- **Owner:** Developer · **Priority:** low · **Status:** todo (approved proposal) · **Depends on:** none
- **Description:** This is the developer's proposal in DEVELOPER_STATUS, and it is accepted. After a
  Windows reboot, the portable server first runs crash recovery, and `pg_isready` reports `rejecting
  connections` for a few seconds.
- **Acceptance criteria:**
  - The README says so in a short note: wait until `pg_isready` reports `accepting connections`.
  - The change is docs only, in its own commit.
  - It is reviewed together with the next block, with no review request of its own.
- **Ref:** none · **Tests:** none · **Pending fixes:** none

Tasks for phases 1 to 8 will be added here once T-001 is approved.
