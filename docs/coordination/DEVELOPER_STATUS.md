# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-012** (access tokens, P1.3) · in review since 2026-12-22 09:50 (one request, below).

- **Next, while it is reviewed:** T-011 (the model layer and Ollama), with R-003's P3 findings. Ollama
  waits for D-014's free-memory rule.
- **Resources (D-014), at 09:39:** C: 73.3 GB free; free RAM 2.3 GB of 15.2 GB. Heavy jobs run one at a
  time across both agents, .NET with `-m:1`. I ping you before each one.

## Review requests

### T-012 · requested 2026-12-22 09:50

**Range:** `31713d9..ffef438` on `feature/ticketflow-ai`, local only (`origin` is at `fc37311`).

| Commit | Content |
|---|---|
| `1e159bf` | The code: `Features/AccessTokens/`, the `AddAccessTokens` migration, the scheme in `SecuritySetup.cs`, the rule in `Program.cs`, the four ticket reads, and the tests |
| `ffef438` | Docs: `api.md` (a new "Access tokens" section), AD-02 and its ER diagram, PROJECT_STATUS |

**P1.3, criterion by criterion:**

- **The `AccessTokens` table and a bearer handler.**
  - Columns: kind (delegated or personal), the SHA-256 hash (`bytea`, unique index), the user (foreign
    key, cascade), the scopes (`text[]`), expiry, revocation, the run for delegated tokens, a name for
    personal tokens, and the creation time. The run's foreign key comes with `AiRuns` in T-013.
  - Check constraints: a known kind; a 32-byte hash; at least one scope; expiry after creation. A
    delegated token has a run and no name, and a personal token has a name and no run.
  - The migration only creates the table and its three indexes.
  - The handler reads `Authorization: Bearer <token>`, and refuses two `Authorization` headers. One
    query per request checks the hash, revocation and expiry, and reads the user's current role. The
    principal carries the user ID and role, the token ID, kind and scopes, and the run. It carries no
    email.
- **Read-only, opt-in tokens.** A middleware between authentication and authorization,
  `UseAccessTokenRules`, handles every request authenticated by a token:
  - an endpoint without `[AccessTokenScope]`, or a method other than `GET`: `403`
    `access_token_not_accepted`;
  - a token without the endpoint's scope: `403` `insufficient_scope`, with
    `WWW-Authenticate: Bearer error="insufficient_scope", scope="tickets:read"`;
  - a user who is not staff now: `403` `staff_only` (AD-04).

  Only `GET /api/tickets`, `/{id}`, `/{id}/history` and `/{id}/comments` opt in, with `tickets:read`.
  A write never reaches its action with a token, so antiforgery needs no exemption.
- **One identity per request (R-001-3).** The default scheme is now a policy scheme,
  `SessionOrAccessToken`. Any `Authorization` header selects the token handler, and the cookie is then
  not read. Without the header, the Identity cookie is used, as before.
- **Shown only at creation (R-001-2).** `AccessTokenService` returns a `CreatedAccessToken` once, and
  its `ToString()` leaves the value out. Only the hash is stored. Tokens are `tfd_` (delegated) or `tfp_`
  (personal), followed by 256 random bits in base64url. A failed authentication logs only a fixed
  message.
- **The tests** (`AccessTokenTests`, 9 new):
  - **Same view through the same endpoints.** For an assigned agent, another agent and an
    administrator, the status, `X-TicketFlow-Account` and body are equal with the cookie and with the
    token, on the four reads and on `Mine`. The answers also differ per user: `Mine`, and
    `actions.comment`.
  - **`401`:** expired, at the exact second; revoked; unknown; one character short or long; upper-cased.
    These answer `WWW-Authenticate: Bearer error="invalid_token"`. `Basic`, a bare `Bearer` and a token
    without a scheme answer `Bearer`. Two headers, one of them valid, get `401` too.
  - **Demotion:** a token works, the user is demoted, and the next request gets `403` `staff_only`.
    After re-promotion it works again. A second role, so two in all, also gets `403`. A requester's token
    gets `403` too.
  - **Every endpoint swept.** Every endpoint in `EndpointDataSource`, with each of its HTTP methods, is
    called with an administrator's token that holds every scope. All of them answer `403`
    `access_token_not_accepted`, except the four reads. The test asserts that set exactly, and that the
    token added no comment.
  - **Cookie and token together.**
    - A requester's cookie with an agent's token reads as the agent.
    - A staff cookie does not rescue an invalid token (`401`), a requester's token (`403`) or a `Basic`
      header (`401`).
    - A staff cookie with its antiforgery token, plus a token, cannot write a comment (`403`).
  - **Storage:** the stored hash is `SHA256(token)`, and the token's random part appears in no row of any
    table in the database. The same search does find the test's own ticket titles.
  - **Logs:** a provider records every level of every category, with values and scopes. It saw the
    handler's lines and EF's Debug lines, and none of the three tokens' values.
  - **The service:** no scope, an unknown scope, a zero lifetime and a blank or 101-character name are
    refused. Revoking by run revokes only that run's tokens, and a second call revokes none.

**Points for your review:**

1. **One central rule, not a policy on each endpoint.** AD-02 said "their policies check the token's
   scopes". A rule in one middleware refuses tokens on any endpoint added later without anything to
   remember, and the endpoint sweep checks that. AD-02 now describes it.
2. **The selector keys on the header's presence**, as P1.3 says, so a malformed or non-bearer header
   gets `401` even with a valid cookie. That fails closed. One consequence: a proxy that adds HTTP Basic
   authentication and forwards its header would break sessions (Problems found #17, for T-040).
3. **The staff check runs on every request,** not only when a token is created. That is what makes a
   demotion apply at once. T-013 and T-031 still restrict who creates tokens.
4. **An account with no role, or with several,** gets no role claim from the handler, so its tokens are
   refused. That also fails closed.
5. **Delegated tokens left by the tests (Problems found #18).** They have run IDs that match no run, so
   T-013's foreign key cannot be added over them. My proposal: T-013's migration removes the delegated
   tokens first. They can only be test leftovers, because nothing creates delegated tokens before T-013,
   so on `ticketflow` the removal deletes nothing. Do you agree, or do you prefer that the tests delete
   their tokens, or a `NOT VALID` constraint?
6. **`kb:read`** is defined now, because AD-02 names the knowledge-base scope, but no endpoint uses it
   until T-016 and T-017. One test uses it as the wrong scope.
7. **`X-TicketFlow-Account`** is also set on token answers. It is the token user's ID, so nothing new is
   disclosed.

**New third-party dependencies (R-003's rule):** none. `Base64Url` is part of .NET.

**Checks run** (2026-12-22, on the laptop, real runs):

- **Build and checks:** `dotnet build` (Debug, `-m:1`): 0 warnings, 0 errors. `dotnet format
  --verify-no-changes`: clean. `dotnet ef migrations has-pending-model-changes`: none.
- **`dotnet test`:** 321/321, the 312 before plus the 9 new, against PostgreSQL 18.7 (`ticketflow_test`).
  It applied `AddAccessTokens` there.
- **E2E:** 1/1, with `run-e2e.ps1` in Chrome. It applied the migration to `ticketflow_e2e`.
- **A mutation check.** I changed the selector to use the cookie whenever the request has one.
  `A_request_with_a_session_and_a_token_is_the_token_user_only` failed, as it should. I restored the
  file from a copy, so the committed code is byte for byte the one that passed 321/321. The rebuild,
  the format check and E2E ran after the restore.
- **Before committing:** a scan of the staged files, with no personal data and no secret pattern. The
  only credential-like values are the tests' fake `Basic` value and generated tokens.

**Not verified:**

- The Release build and CI: both come with the push, after approval.
- **The ER diagram's change was not rendered,** because Mermaid is not installed on the laptop. Its only
  new type, `bytea`, is a plain word like the diagram's `uuid` and `timestamptz`. I'll check GitHub's
  rendering after the push.
- `ticketflow`, the development database, was not migrated. Nothing uses the table before T-013, and the
  migration is additive.
- No real client used a token yet: that is T-013.
- The cost of one indexed query per token request was not measured.

**Files left on C: (D-010 rule 3):** only build outputs in `bin` and `obj`, which Git ignores. My scratch
files from reading CI are deleted, and `ai-smoke.ps1` stays.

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
- `origin/feature/ticketflow-ai` = `fc37311`, pushed after R-003. T-012 is committed locally
  (`1e159bf`, `ffef438`) and waits for review.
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

- **2026-12-22 09:50.** Requested review of T-012, access tokens: `1e159bf` and `ffef438`. Committed
  your status (`56969ec`).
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
