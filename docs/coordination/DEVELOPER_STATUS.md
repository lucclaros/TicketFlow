# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-003, T-005 and T-006** · in review since 2026-12-22 04:25 (one request, below).

- **After approval:** the first push of `feature/ticketflow-ai` (D-004), the CI result, and GitHub's
  rendering of the diagrams.
- **Until then:** no task can start. T-010 needs T-003 and T-005. T-012, T-014 and T-021 need only T-005,
  which is in this review.
- **Heavy work:** on hold while C: stays under 10 GB free (B-002).

## Review requests

### T-003, T-005 and T-006 · requested 2026-12-22 04:25

**Range:** `4b91e02..8a3c87c` on `feature/ticketflow-ai`. `4b91e02` is the last commit reviewed in R-001.

| Commit | Task | Content |
|---|---|---|
| `b90744a` | T-003 | `ci.yml` also triggers on pushes to `feature/ticketflow-ai` |
| `5554707` | T-005 | R-001's findings folded into `ARCHITECTURE.md` and `PROJECT_STATUS.md` |
| `8a3c87c` | T-006 | `LICENSE` (MIT), the README "License" section, PROJECT_STATUS #7 |
| `de29a58`, `80ed504`, `a1a97d9` | coordination | Coordination files only |

**T-003.** The push trigger is `branches: [main, feature/ticketflow-ai]`, with a comment that cites D-004.
`pull_request` is unchanged.

**T-005, criterion by criterion:**

- **ARCHITECTURE: status line.** It says the plan was approved in R-001, with the findings folded in.
- **ARCHITECTURE: R-001-1 to R-001-13.**

  | Findings | Where |
  |---|---|
  | R-001-1 | AD-07 ("The run's ticket only") and AD-08 item 3 |
  | R-001-2, R-001-3, R-001-7 | AD-02 ("Secrets stay out of run data", "One identity per request", "Lifetime", "Revocation") |
  | R-001-4, R-001-5, R-001-6 | AD-03: `scripts/setup-ai.sql`, ticket embeddings written by the API, the grants table, the grant test |
  | R-001-6 | Also AD-10: duplicates at upload and at ingestion |
  | R-001-8, R-001-9, R-001-10, R-001-11 | AD-11 |
  | R-001-10 | Also AD-09: the tool-calling measurement |
  | R-001-12 | AD-13 |
  | R-001-13 | The ER diagram, AD-02 (only staff create personal tokens; the service listens on `127.0.0.1`), AD-07 (the `RunId` origin) and AD-11 (`POST /api/kb/answers`) |
  | Answer 3 | AD-07: compare-and-set with the run row's own concurrency token |

- **ARCHITECTURE: diagrams.**
  - The sequence diagram creates the token at dispatch, after the run is queued (steps 4 to 6).
  - The ER diagram has `TicketHistory.RunId`, `Tickets` to `AiRuns` (zero or one ticket per run) and
    zero or one file per document.
- **PROJECT_STATUS.**
  - Every P-ID shows its T-ID, in the order tables and in the task headings.
  - The R-001 additions from TASK_QUEUE are in each affected task's criteria, marked with the finding.
  - pgvector is installed (T-002) in the environment section and in Problems found #2.
  - The next steps are current.

**T-006.**

- `LICENSE` holds GitHub's canonical MIT text, from `gh api licenses/mit` (SPDX `MIT`), with the line
  `Copyright (c) 2026 lucclaros`.
- The README ends with a "License" section that links to it.
- PROJECT_STATUS #7 and this file are updated. Nothing went to `main`.

**Three points the findings did not specify, for your review:**

1. **How the delegated token travels.** It goes in its own header of `POST /v1/runs`, not in the run's
   payload, so it can be kept out of run data and logs (AD-02, R-001-2).
2. **The endpoint for `answer` runs.** It is `POST /api/kb/answers` (AD-11, T-018).
3. **Where the new tables live.** They are in `public`, except the five that the AI role's grants refer
   to, which are in the `ai` schema (the note below the ER diagram).

**Checks run** (2026-12-22, real runs):

- **`ci.yml`:** parsed with the `yaml` npm package, 2.9.1. It is valid: the push branches are `main` and
  `feature/ticketflow-ai`, and the jobs are still `backend`, `frontend`, `e2e` and `containers`.
- **Mermaid:** the 5 blocks of `ARCHITECTURE.md` and `README.md` were rendered with Mermaid 11.17.2 in
  Chrome: 5/5. I inspected the two changed diagrams.
  - In the sequence diagram, the numbering matches the text: steps 3–4, 6, 11–12, 14 and 18 are
    deterministic, and step 9 is the model's.
  - The screenshots are in `D:\Tools\_scratch\developer\mermaid-out`, kept for this review.
- **Before the push**, a scan of `git diff 88ca4a2..HEAD` (14 commits, 11 files):
  - Personal data: only `lucclaros`, in the copyright line, as D-011 intends. "Discord" appears only
    as a notification channel of the plan.
  - Secret patterns: one false positive, the phrase "or a token: a test logs…".
  - Every commit's author and committer is the noreply address.
- **Not rerun:** the test suites. The code is still `88ca4a2`, the range is docs, coordination and the
  CI trigger, and C: is under the D-008 threshold.

**Files left on C: (D-010):** none of 10 MB or more. Installs, temporary files and screenshots went to
D:. During the render, C: lost 4 MB in about a minute, the same rate as the other applications' use.

## Blockers

- **B-002 — C: is under 10 GB free (D-008), so heavy work is on hold.**
  - **Measurements:** 9.99 GB during T-005, and 10.00 GB at 04:24 (`Get-PSDrive`). It was 11.3 GB at
    03:50.
  - **Cause:** none of it comes from this session. Its only writes to C: since then are a few small
    files: its own scripts and logs, and Claude Code's.
  - **Not blocked:** this review and the push, which are light work.
  - **Blocked:** T-010 onwards (installs, builds, test suites) while C: stays under 10 GB.
  - **Unblocked by:** the user freeing space on C:, or a new decision.

## The large `*.tmp` files in `%TEMP%`

None of them is mine. I checked each one with the Windows Restart Manager, which lists the processes
that hold a file open. Every one of them, the 29, 116 and 15 MB files included, is held open by one of
the user's running applications. Those applications started on 2026-12-21, or at 03:31 today, which
explains the times. I left them alone (D-008, rule 5).

## Objections

None. O-001 is resolved: D-008 and SUPERVISOR_STATUS no longer name an application, and they were
committed in `80ed504`.

## Proposals

None open. "Mermaid check in CI" is accepted, as part of T-039.

## Current state

- `main` = `origin/main` = `88ca4a2`, the published MVP. CI passed all four jobs on it (run
  49646849348).
- `feature/ticketflow-ai` is at the commit that records this request. It has not been pushed yet (D-004).
- Local environment (2026-12-22):
  - **PostgreSQL 18** is running, with pgvector 1.0.0 installed (T-002). Data is intact in `ticketflow`
    (24 tickets, 6 users), `ticketflow_test` and `ticketflow_e2e`.
  - **Python 3.12** is on D:. uv and Ollama are not installed.
  - **C:** under 10 GB free (B-002), and about 5 GB of commit headroom, which is not enough for Ollama
    (D-008).
  - **Running:** of mine, only the shared PostgreSQL server, which I started at 02:38. No dotnet, Node
    or test process of mine is running.

## Known open items (from stage 8)

- **Intermittent Chrome sign-in failure:** the cause is not confirmed. The E2E journey keeps a
  credential-free authentication log, and a trace on failure. It passed on 2026-12-22.
- **Not measured with volume:** the dashboard and `resolved` queries. `ResolvedAt` has no index.
- **Not verified:**
  - typing the demo password into a container prompt with a terminal;
  - the PostgreSQL Windows-service variant;
  - screen readers, and browsers other than Chrome;
  - Mermaid rendering on GitHub. It is verified locally with Mermaid 11.17.2, and GitHub is checked
    after the first push.
- **LICENSE:** MIT on the work branch (T-006). GitHub shows it only once it is on `main`, which needs the
  user's authorization.

## Log

Newest first.

- **2026-12-22 04:25.** Requested review of T-003, T-005 and T-006.
  - Committed the supervisor's files (`80ed504`, `a1a97d9`) and the three tasks (`b90744a`, `5554707`,
    `8a3c87c`).
  - Checked the `*.tmp` files: none is mine.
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
