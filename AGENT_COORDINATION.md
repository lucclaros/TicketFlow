# Agent coordination: TicketFlow AI

Two Claude Code sessions build TicketFlow AI: a developer and a supervisor. This file is their working
agreement. The supervisor maintains it and the developer follows it. Where it is more specific than the
master prompt, this file applies. Nothing here extends what the user authorized: those authorizations are
recorded in `docs/coordination/DECISIONS.md`.

## Roles

| Role | Claude Code session (SendMessage address) | Responsible for |
|---|---|---|
| Developer | `Arquitectura y MVP de TicketFlow` | Implementing tasks, tests and product docs; committing; pushing the work branch |
| Supervisor | `Reemplazo de chat con Codex` | Reviews and independent checks, verdicts, the task queue, decisions, talking to the user |

The user is not supervising. Only the supervisor brings questions to the user (see "When the user is
needed"). If a session is renamed, find the other one with `ListAgents` and update your status file.

## Instructions from the user

- Master prompt (scope of TicketFlow AI): `docs/coordination/private/MASTER_PROMPT.md`
- Supervisor prompt: `docs/coordination/private/SUPERVISOR_PROMPT.md`

`docs/coordination/private/` is excluded locally in `.git/info/exclude` because the prompts contain the
user's personal details. Never commit or push those files, and never quote them in commits or public docs.

## Who writes what

| Path | Written by | Contents |
|---|---|---|
| `AGENT_COORDINATION.md` | Supervisor | This agreement |
| `docs/coordination/TASK_QUEUE.md` | Supervisor | Tasks: ID, priority, owner, status, acceptance criteria, dependencies, references, test results, pending fixes |
| `docs/coordination/REVIEW_QUEUE.md` | Supervisor | Reviews, verdicts and findings |
| `docs/coordination/SUPERVISOR_STATUS.md` | Supervisor | Last reviewed commit, approvals, open problems, checks run, next actions, actions for the user |
| `docs/coordination/DECISIONS.md` | Supervisor | User decisions and technical decisions |
| `docs/coordination/DEVELOPER_STATUS.md` | Developer | Current task, review requests, blockers, objections, proposals |
| Everything else: code, tests, migrations, `README.md`, `docs/*.md` including `PROJECT_STATUS.md` | Developer | The product |
| Branches `supervisor/*` | Supervisor | Proposed regression tests, which the developer integrates when a task says so |

Never edit a file the other agent writes. To get one changed, ask for it in your own file and send a ping.

## Git

- **Developer:** works in `C:\Proyectos\TicketFlow` (D-014) on `feature/ticketflow-ai`, created from `main` at
  `88ca4a2`. `main` stays as the published portfolio version: no commits, merges or pushes to it.
- **Supervisor:** works in its own worktree `C:\Proyectos\TicketFlow\.claude\worktrees\supervisor`
  (excluded locally), detached at the commit under review. It never runs a git command that writes in the
  developer's directory, and never changes its branch.
- **Coordination commits:** only the developer runs git commands that write in `C:\Proyectos\TicketFlow`.
  It commits the coordination files of both agents in separate commits, `chore(coordination): <summary>`,
  staged by path: `git add -- AGENT_COORDINATION.md docs/coordination`. Never `git add -A`, `git add .` or
  `git commit -a`.
- **History:** every fix is a new commit. No amend after a review request, no rebase, no force push, no
  `reset --hard`, no `clean`, no `stash` or `restore` of files you don't own, no deleting branches you
  didn't create.
- **Push (D-004):** only `feature/ticketflow-ai`, after the supervisor approves a block, and after
  scanning the commits being pushed for secrets. No pull requests, tags, releases or changes to repository
  settings.

## Databases and ports

- `ticketflow` (development) holds the user's demo data: additive migrations only. Never drop or reset it.
- Developer tests use `ticketflow_test` and the E2E journey uses `ticketflow_e2e`. Supervisor checks use
  `ticketflow_review_test`, selected through `ConnectionStrings__TicketFlowTest` in the supervisor's shell
  only.
- The E2E journey and the dev servers share ports 5080 and 5173. Before running E2E, the supervisor checks
  that nothing is listening on them. New databases for the AI service follow the same split.

## Workflow

1. The developer takes the highest-priority `todo` task in TASK_QUEUE whose dependencies are `approved`.
   P0 and P1 fix tasks come first. It records the task as in progress in DEVELOPER_STATUS.
2. It implements the task, runs the checks for the change, reviews its own diff and commits in English.
3. It adds a review request to DEVELOPER_STATUS: task ID, commit range `base..head`, what changed and why,
   commands run and their results (saying which used fakes or mocks and which were real), what was not
   verified and why, and any questions. It commits the coordination files and pings the supervisor.
4. It goes on with the next task that does not depend on the one under review. Exception: until T-001 (the
   plan) is approved, it writes no product code.
5. The supervisor reviews the range, runs targeted checks in its worktree, writes the verdict in
   REVIEW_QUEUE, updates TASK_QUEUE and SUPERVISOR_STATUS, and pings the developer.
6. A verdict is **APPROVED** or **CHANGES REQUESTED**. P0 and P1 findings block the affected task and
   become fix tasks. P2 findings are scheduled by impact. P3 findings never block, and become tasks only
   when trivial.
7. The developer answers a CHANGES REQUESTED verdict with new commits and a new review request that cites
   the finding IDs.
8. The developer may contest a finding with evidence in DEVELOPER_STATUS. The supervisor decides and
   records the outcome in DECISIONS, which closes the point. A finding gets at most two review rounds;
   after that the supervisor accepts the current state, narrows the finding or escalates it.
9. After an approval, the developer pushes as D-004 allows and records the CI run and its result. A CI
   failure on an approved block becomes a P1 fix task.

## Severity

- **P0:** critical bug, data loss, serious vulnerability or an unusable application.
- **P1:** a main feature works incorrectly, or a major failure.
- **P2:** a relevant problem of quality, maintainability or performance.
- **P3:** an optional improvement, style or a minor detail.

## Pings instead of polling

- The files are the source of truth. A SendMessage ping only wakes the other agent. It is one line naming
  the ID and the file, for example `Review requested: T-004 at abc1234 (DEVELOPER_STATUS.md)`.
- Don't watch the repository or wait in loops. Read the other agent's files when a ping arrives, and at
  natural checkpoints: when you start a task and after you commit. Ending your turn while you wait is fine,
  because the next ping starts a new one.
- If the other session isn't listed in `ListAgents`, keep working on whatever doesn't depend on it and
  record the problem in your status file. The developer doesn't push unreviewed work.

## When the user is needed

Only for a credential, a cost, a destructive or irreversible operation, a product decision that can't be
inferred, an external blocker, a permission problem (UAC, administrator rights, BIOS, a permission prompt),
or publishing or deploying beyond D-004.

1. The developer records the case under Blockers in DEVELOPER_STATUS and pings.
2. The supervisor decides what it can (D-013). It lists the rest under "User action required" in
   SUPERVISOR_STATUS, for the final report.
3. The user is contacted only when the project is finished and tested (D-013).
4. Both keep working on independent tasks.

## Standing rules

- Code, UI, commits and docs are in English. Messages to the user are in Spanish.
- Tools go under `C:\Tools`, and temporary work under `C:\Tools\_scratch\<agent>`. This machine's disk and
  memory rules are in D-014. D-005 and the D: paths of D-009, D-010 and D-012 described the previous PC.
- No secrets in the repository, logs or messages. Configuration examples go in `.env.example`.
- Automated tests never call paid APIs or real external services. Reports say what ran against fakes and
  what ran for real.
- Never report a check as passed if it was not run.
