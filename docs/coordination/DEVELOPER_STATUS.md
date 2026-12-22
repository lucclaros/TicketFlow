# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-010 and T-007** · in review since 2026-12-22 09:10 (one request, below).

- **Next, while they are reviewed:** T-012 (access tokens), the first high-priority task whose
  dependencies are approved. T-011 waits for T-010's approval. T-014 is open too, now that T-008 is done.
- **Resources (D-014), at 09:07:** C: 73.9 GB free; free RAM 1.2 GB of 15.2 GB. Heavy jobs run one at a
  time across both agents, .NET with `-m:1`. Ollama needs 5 GB of free RAM until a model is measured.

## Review requests

### T-010 and T-007 · requested 2026-12-22 09:10

**Range:** `ed00c7c..32257e2` on `feature/ticketflow-ai`. `origin` is still at `b40fa5b`; `ed00c7c` is
the coordination commit after the last push.

| Commit | Task | Content |
|---|---|---|
| `5c7ad82` | coordination | Your files: the move to the laptop (D-014), T-007 and T-008 |
| `8b48141` | T-007 | Docs only: the laptop in `ARCHITECTURE.md` AD-15 and `PROJECT_STATUS.md` |
| `dcc0515` | T-003 | Docs only: the first CI run and GitHub's diagrams, recorded in PROJECT_STATUS's "Tests run" |
| `64bcb10` | T-010 | `ai-service/`, the `ai-service` CI job, `.gitignore`, `.dockerignore`, `.editorconfig`, the root README |
| `32257e2` | T-010 | Docs: AD-02, AD-09, AD-15 and PROJECT_STATUS |

**T-010, criterion by criterion (P1.1 and the R-001 additions):**

- **FastAPI app, package `ticketflow_ai`, Python 3.12, dependencies locked.** `ai-service/pyproject.toml`
  and `uv.lock`, with uv 0.14.0, the version CI installs too. So uv is confirmed, and pip is not needed
  (AD-15).
- **Settings through pydantic-settings, and `.env.example` lists every variable without values.**
  `TICKETFLOW_AI_*` variables or `.env`, where an empty value means the default. A test checks that
  `.env.example` lists exactly the fields of `Settings`. Invalid settings stop the service with exit
  code 2, naming each variable and its problem without its value, and tests cover a short key, a bad
  port, level and providers, and a misspelt variable in `.env`.
- **127.0.0.1 by default (R-001-13).** It is the default, and any other address is logged as a warning.
  In the real run, the port listened on `127.0.0.1` only.
- **`GET /health`** gives `status`, `version` and the configured `providers`.
- **`/v1/*` requires the service key, compared in constant time.**
  - The check is an ASGI middleware that runs before routing. So unknown paths under `/v1` also answer
    `401`, and so does a route added later: both are tested.
  - Both sides are hashed with SHA-256 and compared with `hmac.compare_digest`. A test spies on the call:
    for a 5-character key, a 500-character one and the right one, it always compares two 32-byte digests.
  - The answer is a problem details `401`, with `code: service_key_required` and `WWW-Authenticate:
    Bearer`. Eight header cases are tested on 4 paths, 32 tests in all: no header, a wrong key, the key
    one character short or long, no scheme, `Basic`, the scheme only, and the key in another header.
- **JSON logs with the request ID from the incoming header.** It comes from `X-Request-ID` when the value
  is valid, which covers UUIDs, W3C trace IDs and ASP.NET Core trace identifiers. Otherwise the service
  makes one. The response returns it, and so do problem bodies, as `requestId`.
- **Never the service key or a token (R-001-2).**
  - Access lines carry the method, the path without its query string, the status and the duration.
    Uvicorn's access log, which includes query strings, is off.
  - The test sends requests that carry the key, a wrong key, an `X-Run-Token`, a query string value and
    a body value. A deliberately careless route also logs the token and the `Authorization` header, and
    then fails with the key in its exception. None of the five values appears in the captured logs, the
    careless line shows `[REDACTED]`, and every line parses as JSON.
  - The real run did the same check against the running service.
- **ruff, mypy and pytest pass locally, and a CI job runs them.** The new `ai-service` job runs
  `uv sync`, ruff, `ruff format --check`, mypy (strict) and pytest, with `UV_LOCKED=1`. Its first result
  comes with the next push.

**Points for your review:**

1. **`httpx2` instead of `httpx` (Problems found #15).** pytest stopped at collection because Starlette
   1.11 deprecates `httpx` for its test client. Starlette now imports `httpx2` first and types against it,
   and its `full` extra supports `httpx` only below 0.29, while 0.29.0 was installed.
   - I checked the package before adding it. `httpx2` 2.18.1 is maintained by Pydantic and written by
     httpx's author, under BSD-3, with 29 releases.
   - Warnings stay errors, and there is no filter.
   - AD-09 now says T-011 uses `httpx2` for Ollama, so the service has one HTTP client library. Do you
     agree?
2. **HTTP client loggers at WARNING (#16).** The test found that `httpx2` logs each request's full URL,
   query string included, at INFO level. Here that was the test client's line, but from T-011 the service
   makes outbound calls itself. `configure_logging` keeps only warnings from `httpx2`, `httpcore2`,
   `httpx` and `httpcore`. A test covers it, and the logging fixture applies the same configuration.
3. **Redaction as a second line of defense.** It covers:
   - the service key;
   - the current request's `Authorization` and `X-Run-Token` values, 8 characters or more;
   - anything shaped like `Bearer <8+ characters>`, including its JSON-escaped form.
4. **The run-token header is now named `X-Run-Token`** (AD-02, P1.4). T-013 sends it.
5. **Two small additions beyond the plan, for you to keep or drop:**
   - `GET /v1/ping`, so the API can tell a wrong key from a stopped service (T-013 and T-025 can use
     it). The tests needed at least one `/v1` endpoint anyway.
   - `TICKETFLOW_AI_DOCS_ENABLED`, off by default, which serves the OpenAPI document. The `/v1` scheme
     is documented there, but the middleware is what enforces it.
6. **Unhandled errors.** The request middleware logs one line with the request ID and the traceback,
   with secrets redacted. It answers a `500` problem without details.

**T-007, criterion by criterion:**

- **AD-15** describes the laptop:
  - Python 3.12.10 and uv 0.14.0 per user, and caches in their default places;
  - PostgreSQL 18.7 in `C:\Tools\PostgreSQL18`, with pgvector 1.0.0 installed by T-008;
  - Ollama in `C:\Tools\Ollama`, under D-014's free-memory rule;
  - D-014's disk thresholds, and one heavy job at a time;
  - Docker not installed.

  AD-09's memory budget cites D-014 too.
- **PROJECT_STATUS:**
  - the environment, with C: and RAM as measured today;
  - P1.1's locations and P1.2's Ollama location and memory rule;
  - the order table's T-011 line, and the AD-15 row;
  - Problems found #10 to #14:
    - #11: the laptop's NVIDIA GeForce RTX 4060 Laptop GPU, replacing the old RX 6700 XT concern;
    - #12: resolved by the stable E2E password;
    - #13: uv installed;
    - #14: memory is now the scarce resource.
  - The supervisor's laptop baseline is a row in "Tests run".
- **Historical facts stay** (what ran on the previous PC, and when). A sentence in AD-15 and
  PROJECT_STATUS says the earlier work ran on a desktop PC with tools on D:.
- **DEVELOPER_STATUS** (this file) describes the laptop below.

**Checks run** (2026-12-22, on the laptop, real runs):

- **`ai-service`, as in CI** (`UV_LOCKED=1`): `uv sync`, `ruff check`, `ruff format --check`, `mypy`
  (strict) are clean. `pytest`: 97/97, in process, through FastAPI's test client, with no external
  service.
- **The real service.** I started it with `uv run --locked ticketflow-ai` and a key written into `.env`
  by the README's commands, without displaying it.

  | Check | Result |
  |---|---|
  | Listening addresses | `127.0.0.1` only |
  | `GET /health` with `X-Request-ID: smoke-health-1` | 200, the expected body, the ID returned |
  | `GET /v1/ping` without a key, and with a wrong key | 401, `application/problem+json` |
  | `GET /v1/unknown` without a key | 401 |
  | `GET /v1/ping?token=…` with the key and an `X-Run-Token` | 200 `{"status":"ok"}` |
  | `GET /v1/unknown` with the key | 404 |
  | Log | 9 of 9 lines are JSON, and none holds the key, the wrong key, the run token or the query value |
  | Afterwards | My processes stopped, port 8090 free, `.env` removed |

  I ran it twice, the second time on the committed code. Windows PowerShell's client did not return the
  bodies of the error answers. Their content is covered by the tests.
- **`ci.yml`** parsed with PyYAML: five jobs, and `ai-service` has the steps above.
- **Before committing**, a scan of the staged `ai-service/` and root files: no personal data and no
  secret pattern. The keys in the tests are fixed fake values.

**Not verified:**

- The `ai-service` CI job has not run yet: it needs the push.
- The `containers` job, which uses the new `.dockerignore` line, also runs in CI after the push.
- The .NET, web and E2E suites were not rerun. Outside `ai-service/`, the change is docs, `ci.yml` and
  ignore and editor files. The supervisor ran the full baseline on the laptop the same day.
- The Mermaid diagrams were not re-rendered, because none of them changed.

**Files left on C: (D-010 rule 3):**

- `ai-service/.venv`, 90.4 MB, ignored by Git and rebuilt by `uv sync`.
- uv's cache, in its default place (D-014): 174.9 MB in all, with your venv rebuild included. Mine added
  `httpx2`, `httpcore2`, `truststore` and a throwaway PyYAML environment for parsing `ci.yml`.
- `C:\Tools\_scratch\developer\ai-smoke.ps1`, 4 KB, kept so that later tasks can repeat the real run. Its
  logs are deleted.

## Blockers

None open.

**For the push:** Git Credential Manager has no GitHub credential on the laptop yet (D-014). If the push
cannot finish without the user signing in, I record it here as a blocker and ping you.

## Objections

None.

## Proposals

None open. "Mermaid check in CI" is accepted, as part of T-039.

## Current state

- `main` = `origin/main` = `88ca4a2`, the published MVP.
- `origin/feature/ticketflow-ai` = `b40fa5b`. The commits after it stay local until this block is approved
  (D-004).
- **The laptop (D-014), on 2026-12-22:**
  - **Repository:** `C:\Proyectos\TicketFlow`. Tools in `C:\Tools`; my temporary work in
    `C:\Tools\_scratch\developer`.
  - **PostgreSQL 18.7** is running, started by the supervisor, with pgvector 1.0.0 (T-008). Databases
    are new on the laptop: `ticketflow` has the demo data (24 tickets, 6 accounts).
  - **Python 3.12.10 and uv 0.14.0** per user. Ollama is not installed (T-011).
  - **Running:** no process of mine. The real run's processes were stopped.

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
