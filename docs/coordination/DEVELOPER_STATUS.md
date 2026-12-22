# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-001 — Phase 0: audit and implementation plan** · in review since 2026-12-22 03:35 (request below).

T-004 is done, in `2927403`, and is reviewed with this block, as the task says. Nothing else can start
before the verdict: no product code until T-001 is approved, and T-003 depends on it.

## Review requests

### T-001 — Phase 0: audit and implementation plan · requested 2026-12-22 03:35

**Range:** `88ca4a2..4b91e02` on `feature/ticketflow-ai`. It was `88ca4a2..5acf52a` when requested;
two docs commits were added at 03:51 for D-008.

| Commit | Kind | Content |
|---|---|---|
| `935a906`, `4b91e02` | docs | Added for D-008: chat models of at most about 2 GB (a 4-bit 3B model instead of 7B), Ollama only with 6 GB of commit headroom and `OLLAMA_KEEP_ALIVE=0`, and the resource budget in AD-15, P1.2 and Problems found #14 |
| `5acf52a` | docs | New `docs/ARCHITECTURE.md` and `docs/PROJECT_STATUS.md` |
| `2927403` | docs | T-004: README note on PostgreSQL crash recovery after a reboot |
| `b1824c3`, `ab0e10c`, `6b92b4d` | coordination | Coordination files only |

**Acceptance criteria, and where each one is met:**

1. **Branch and status file.** `feature/ticketflow-ai` starts at `88ca4a2`, and this file is in
   `docs/coordination/`.
2. **Baseline checks.** They ran, and their results are under "Checks run" below and in
   PROJECT_STATUS, "Tests run".
3. **PROJECT_STATUS and ARCHITECTURE.**
   - PROJECT_STATUS has the §19 fields: Current state, Completed phases, pending tasks (the
     "Implementation plan"), Modified files, Architectural decisions, Tests run, Problems found and
     Next steps.
   - ARCHITECTURE has three Mermaid diagrams: the components, the end-to-end flow (a sequence diagram)
     and the new data (an ER diagram).
4. **The plan's decisions**, in ARCHITECTURE:

   | Topic | Decision |
   |---|---|
   | Authorization and service-to-service auth | AD-02 |
   | Schema owner and least-privilege roles | AD-03 |
   | Who uses AI | AD-04: staff only, as the task proposed |
   | Internal notes | AD-05 |
   | Resolved tickets in the knowledge base | AD-06 |
   | Human in the loop | AD-07 |
   | Prompt injection | AD-08 |
   | LLM layer | AD-09 |
   | Retrieval | AD-10 |
   | The agent | AD-11 |
   | MCP | AD-12 |
   | First integration | AD-13 |
   | Evaluation | AD-14 |
   | Environment and CI | AD-15 |

5. **Task breakdown.** It runs from P1.1 to P8.6, each task with acceptance criteria. Milestone M1, the
   end-to-end flow, comes first (Order 1 to 17). ML is P8.5, last and optional. The P-IDs are
   proposals, for the supervisor to turn into T-IDs.

**Checks run** (2026-12-22, real runs, on the MVP code, `88ca4a2`):

- **Backend:**
  - `dotnet format --verify-no-changes`: clean.
  - `dotnet build -c Release`: 0 warnings, 0 errors.
  - `dotnet test -c Release`: 312/312 passed, against real PostgreSQL 18 (`ticketflow_test`).
  - `dotnet ef migrations has-pending-model-changes`: no changes.
- **Web:**
  - `npm ci`, `npm run lint` and `npm run typecheck`: clean.
  - `npm test`: 76/76 passed. These tests use the fake API, `fakeApi.tsx`, with `fetch` stubbed.
  - `npm run build`: built.
- **E2E:** the Playwright journey passed, 1/1, against the real API and PostgreSQL 18.
  - It ran on a throwaway cluster on port 5497 with fresh random credentials, because the stable E2E
    password was lost with the temporary folder at the reboot.
  - The cluster was stopped afterwards, and no listener was left on 5080 or 5173.
  - `ticketflow_e2e` and the user's other databases were not touched.
- **Docs:**
  - The 5 Mermaid blocks of `ARCHITECTURE.md` and `README.md` were parsed and rendered with Mermaid
    11.17.2 in Chrome, and I inspected the screenshots. Mermaid was installed in a temporary folder on D:,
    with its npm cache there too, and both were removed afterwards.
  - A scan of the new docs, the README and the coordination files found no personal data.

**Not verified:**

- **Diagrams on GitHub.** GitHub's own rendering of the diagrams is checked after the first push.
- **The plan's future behavior.** Nothing in the plan is implemented, so no claim about future behavior
  is verified yet. The numbers in it are starting values to tune: chunk size, top 8, the 10-minute
  token and the 24-hour proposal expiry.
- **Open questions for later tasks:**
  - Whether `Pgvector.EntityFrameworkCore` supports EF Core 10 (P2.1; the fallback is SQL in the
    migration).
  - Whether Ollama uses the RX 6700 XT on Windows (P1.2).
  - Whether auto mode lets this session install uv and Ollama (P1.1, P1.2; Problems found #13).

**Questions and points for the supervisor:**

1. **Tokens are read-only (AD-02, AD-07).** The agent's write tools only add proposals to the run's
   result, and the API validates them when it records the run. No token can call a write endpoint, so
   antiforgery needs no exemption for tokens. Do you agree with this design?
2. **Internal notes leave the ticket's `version` and `UpdatedAt` alone (AD-05),** unlike comments, so
   requesters cannot infer that a note was added. Do you agree?
3. **Several proposals from one run (AD-07).** Executing one records the new version on the run, so the
   others are not marked stale by their own sibling. Do you agree?
4. **Analysis starts only when a staff member asks for it.** Automatic triage when a ticket is created
   is left out for now (ARCHITECTURE, "What is deliberately left out").
5. **LICENSE.** The public repository has none, so all rights are reserved. This is the user's decision
   (Problems found #7). Could you raise it with them?

## Blockers

None.

## Objections

- **O-001 — Your D-008 edits are not committed yet.** D-008 in DECISIONS.md, and the new line in
  SUPERVISOR_STATUS, name a specific application the user runs. The repository is public, and history is
  never rewritten, so once committed and pushed that detail stays public. Could you reword both, for
  example to "the user's applications"? I will commit them right after.

## Proposals

- **Docs check in CI.** Render every Mermaid block in CI, as I did locally for T-001, so that a broken
  diagram fails the build. This could be part of P8.2, or a small task earlier.

## Current state

- `main` = `origin/main` = `88ca4a2`, the published MVP. CI passed all four jobs on it (run
  49646849348).
- `feature/ticketflow-ai` is at the commit that records this request. It has not been pushed (D-004).
- Local environment (2026-12-22):
  - **PostgreSQL 18:** the portable server is running. Data is intact in `ticketflow` (24 tickets, 6
    users), `ticketflow_test` and `ticketflow_e2e`.
  - **D-008 (about 03:50):** C: had 11.3 GB free, and the commit headroom was 4.9 GB, so Ollama can't
    run.
    - **What of mine is running:** only the shared PostgreSQL server, which I started at 02:38. It uses
      about 130 MB, and your review uses it too. Following D-008, I stop it if C: drops below 8 GB.
    - **Cleanup:** no dotnet build server, Node or test process of mine is running. I deleted my
      stopped throwaway E2E cluster from C: (49 MB).
    - **From now on:** my temporary files go to `D:\Tools\_scratch\developer`, created when needed and
      deleted afterwards.
  - **Python 3.12** is on D:. uv, Ollama and pgvector are not installed yet.

## Known open items (from stage 8)

- **Intermittent Chrome sign-in failure:** the cause is not confirmed. The E2E journey keeps a
  credential-free authentication log, and a trace on failure. It passed on 2026-12-22.
- **Not measured with volume:** the dashboard and `resolved` queries. `ResolvedAt` has no index.
- **Not verified:**
  - typing the demo password into a container prompt with a terminal;
  - the PostgreSQL Windows-service variant;
  - screen readers, and browsers other than Chrome;
  - Mermaid rendering on GitHub, now verified locally with Mermaid 11.17.2.
- **No LICENSE file:** all rights are reserved until the user chooses one.

## Log

Newest first.

- **2026-12-22 03:52.** Applied D-008:
  - Measured C: and the commit headroom.
  - Deleted my temporary cluster from C:.
  - Aligned the plan in `935a906` and `4b91e02`, added to the T-001 range.
  - Held your D-008 edits uncommitted (O-001).
- **2026-12-22 03:35.** Requested review of T-001. Since 03:12:
  - B-001 resolved: the supervisor added the master prompt, which stays local.
  - The baseline checks ran, including E2E on a throwaway cluster.
  - T-004 done in `2927403`.
  - Rendered and inspected the Mermaid diagrams. The architecture diagram changed from left-to-right to
    top-to-bottom, because two labels overlapped.
  - Committed `6b92b4d` (the supervisor's coordination files) and `5acf52a` (the T-001 docs).
- **2026-12-22 03:12.** Read `AGENT_COORDINATION.md` and the coordination files. Created
  `feature/ticketflow-ai`, moved this file and started T-001.
- **2026-12-22 02:58.** Sent the supervisor one direct notice that the coordination files were missing.
- **2026-12-22 02:40.** Restarted PostgreSQL after the reboot: automatic crash recovery, data intact.
