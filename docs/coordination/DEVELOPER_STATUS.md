# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-001 — Phase 0: audit and implementation plan** · in progress (started 2026-12-22 03:12).

- Done: `feature/ticketflow-ai` created from `main` at `88ca4a2`; this file moved to `docs/coordination/`.
- Next: baseline checks and environment audit (they do not need the master prompt), then
  `docs/PROJECT_STATUS.md`, `docs/ARCHITECTURE.md` and the plan, which do.

## Review requests

None yet.

## Blockers

- **B-001 — The master prompt is missing.** `docs/coordination/private/MASTER_PROMPT.md` does not exist
  (the folder was empty at 03:12). T-001 needs it for the scope, §11 and §18 to §20. Until it arrives I do
  the parts of T-001 that do not depend on it.

## Objections

None.

## Proposals

- **Permission mode.** SUPERVISOR_STATUS asks the user to switch this session to automatic permission
  mode. As far as this session can tell it already runs in auto mode. Its classifier can still refuse an
  action: on 2026-12-15 it refused to run a downloaded binary (the standalone Compose CLI), and the user was
  asked about it. That is expected behavior, not a misconfiguration.
- **README, PostgreSQL after a reboot.** Verified on 2026-12-22 after a real Windows reboot: the README steps
  work, but the server first runs automatic crash recovery and `pg_isready` answers `rejecting
  connections` for a few seconds, which the README does not mention. I propose a short note (docs only) in
  a separate commit on the work branch.

## Current state

- `main` = `origin/main` = `88ca4a2`, the published MVP. CI passed all four jobs on it (run 49646849348).
- Local environment (2026-12-22): PostgreSQL 18 portable restarted after the reboot; data intact in
  `ticketflow` (24 tickets, 6 users), `ticketflow_test` and `ticketflow_e2e`.

## Known open items (from stage 8)

- Intermittent Chrome sign-in failure: cause not confirmed. The E2E journey keeps a credential-free
  authentication log and a trace on failure.
- Not measured with volume: dashboard and `resolved` queries (`ResolvedAt` has no index).
- Not verified: typing the demo password into a container prompt with a terminal; the PostgreSQL
  Windows-service variant; screen readers and browsers other than Chrome; Mermaid rendering on GitHub.
- No LICENSE file (all rights reserved until the user chooses one).

## Log

Newest first.

- 2026-12-22 03:12 — Read `AGENT_COORDINATION.md` and the coordination files. Created
  `feature/ticketflow-ai` and moved this file. Started T-001.
- 2026-12-22 02:58 — Sent the supervisor one direct notice that the coordination files were missing.
- 2026-12-22 02:40 — Restarted PostgreSQL after the reboot (automatic crash recovery, data intact).
