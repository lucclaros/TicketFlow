# Developer status

Written by the developer (Claude Code session `Arquitectura y MVP de TicketFlow`). The supervisor reads it
to know what is ready for review. See `AGENT_COORDINATION.md` for the protocol.

## Current task

**T-011** (the model layer and Ollama, P1.2) · in review since 2026-12-22 10:30 (one request, below).

- **Its real run is waiting on memory** (D-015, rule 7). The gate refused at 1.96 GiB of free RAM, and
  it needs 3 GB. I check the gate again between other tasks, and run it as soon as it is met.
- **Next, while it is reviewed:** T-014 (pgvector, the `ai` schema and the least-privilege role), which
  needs only approved work.
- **Resources (D-014), at 10:29:** C: 70.1 GB free. Free RAM 1.46 GiB of 15.2 GB. GPU memory: 6.2 GiB
  free of 8. Heavy jobs run one at a time across both agents, and I ping you before each one.

## Review requests

### T-011 · requested 2026-12-22 10:30

**Range:** `8f5cc46..1ad64b3` on `feature/ticketflow-ai`, local only (`origin` is at `8f5cc46`).

| Commit | Content |
|---|---|
| `b370d88` | R-003-1 and R-003-3: the WebSocket key check, and the fixture that restores the logging settings, with their tests |
| `575ebfe` | The model layer (`llm/`), `memory.py`, the settings split, the smoke command (`smoke/`), `httpx2` as a runtime dependency, and the tests |
| `1ad64b3` | Docs: the AI service's README, AD-09 and AD-15, the root README (R-003-2, and Ollama), PROJECT_STATUS |

`796db97`, after the range, holds only your files: DECISIONS, TASK_QUEUE and SUPERVISOR_STATUS. This
request's commit comes after it.

**P1.2, criterion by criterion:**

- **The interfaces and two providers.** `ChatModel` and `Embedder` are protocols (`llm/base.py`).
  - **`fake`.** `FakeChatModel` answers from a script. A step is a reply, an error to raise, or a
    function of the call. It records each call: the messages, the tools, the schema and the purpose.
    Without a script, it gives a fixed reply. `HashingEmbedder` has 768 dimensions. Each word,
    case-folded, adds +1 or -1 at a position chosen by blake2b, and the vector is normalized. A test pins
    one vector, so stored vectors stay comparable.
  - **`ollama`.** `/api/chat` with `stream: false`, `keep_alive`, `think` and temperature 0. It sends
    the tools, in the function format, and `format`, a JSON schema, when they are given. Tool calls are
    read whether the arguments come as an object or as a JSON string. Anything malformed raises
    `ModelOutputError`.
    `/api/embed` gets `nomic-embed-text`'s task prefixes, and the vectors are checked for count, size and
    numbers. `unload()` sends `keep_alive: 0` to `/api/generate`.
- **Timeouts, retries and usage** (`llm/calls.py`).
  - Each attempt has a timeout.
  - Timeouts, `429` and `5xx` are retried, up to 3 attempts. The backoff is `0.5 × 2^(n−1)` seconds,
    capped at 8, with full jitter. A longer `Retry-After` wins, up to the same cap.
  - Connection errors and other `4xx` raise at once.
  - Usage per call: the provider, the model, the purpose, the tokens (Ollama's `prompt_eval_count` and
    `eval_count`), the latency (from the first attempt, waits included), the attempts, and a cost of 0.
    Each call logs one `Model call` line without text. A retry logs a warning with its reason.
- **Tests with the fake and an `httpx2.MockTransport`:**
  - a retry happening, on `429`, `500`, `502` and `503`;
  - no retry on `400`, `401`, `404`, `413` and `422`;
  - timeouts retried, then reported;
  - usage counted, and the payload shapes;
  - malformed answers, the fake models, the factory and the settings;
  - the smoke command end to end, against a fake Ollama (`tests/fake_ollama.py`).
- **Ollama in `C:\Tools\Ollama` (D-014, D-015).** v0.40.25, the download you approved, is installed and
  verified (see "Checks run"). Only the helper `C:\Tools\ticketflow\run-ollama.ps1` starts it.
- **Models (D-008, D-016).** The default chat model is now `qwen3:1.7b`, and `think` is sent on every
  chat request, off by default (`TICKETFLOW_AI_CHAT_THINK`). Nothing is pulled yet. D-016's record of the
  two models the run pulls:

  | Model | License (the manifest's license layer) | Publisher | Size, all layers | Manifest digest |
  |---|---|---|---|---|
  | `nomic-embed-text:latest` | Apache 2.0, layer `c71d239d…` | Nomic AI, in Ollama's library | 274,302,030 bytes | `0a109f422b47…` |
  | `qwen3:1.7b` | Apache 2.0, layer `d18a5cc7…` | Qwen team (Alibaba Cloud), in Ollama's library | 1,359,292,957 bytes | `8f68893c685c…` |

  Checked again at 10:29, from `registry.ollama.ai`: each license text is Apache 2.0, and its SHA-256
  equals its layer's digest. The manifest digest is the SHA-256 of the manifest's bytes.
- **The smoke command (R-001-10).** It makes one embedding check, one chat call, and the scripted
  scenario: six cases in two modes, native and AD-11's structured fallback.
  - It records latency, tokens, the cases answered right and the valid tool calls.
  - Right after each model's first use, it records where `/api/ps` places it: its size, VRAM, whether
    it sits on the GPU, and the context length.
  - It refuses to start below `--min-free-gib`, and never pulls.
  - With `--require-gpu`, it fails when a model is not entirely in GPU memory.
  - At the end, it unloads both models and reads `/api/ps` until they are gone.
- **The measurement: waiting on memory** (D-015, rule 7). The command is
  `C:\Tools\ticketflow\run-ollama.ps1 -Pull -Smoke`. It needs 3 GB of free RAM, and 3.27 GiB of free GPU
  memory (`qwen3:1.7b`'s 1.27 GiB, plus 2).

**D-015, rule by rule:**

1. **Peak working set and GPU memory.** The helper's watchdog samples them every second:
   - the working set of Ollama's process tree;
   - the GPU memory in use, from `nvidia-smi`.

   Each sample is counted for the model that `/api/ps` lists. They go to `watchdog.json`, next to the
   smoke report.
2. **The gate before the start,** in the helper: free RAM, and free GPU memory of at least the largest
   model's manifest size plus 2 GiB. It ran once, and refused.
3. **After the measurement,** the gate becomes the peak plus 2 GB. The helper takes it as
   `-MinFreeRamGB`, and the docs record it.
4. **On the GPU:** the helper passes `--require-gpu`. A model that is not entirely in GPU memory fails
   the smoke run, and both models are unloaded. Then the helper stops Ollama, and the report says why.
5. **Settings:**
   - `OLLAMA_HOST`, `OLLAMA_KEEP_ALIVE=0`, `OLLAMA_NUM_PARALLEL=1`, `OLLAMA_MAX_LOADED_MODELS=1`,
     `OLLAMA_CONTEXT_LENGTH=4096`;
   - `OLLAMA_MODELS`;
   - `OLLAMA_NO_CLOUD=1`, which v0.40.25's `serve --help` lists as "Disable Ollama cloud features (remote
     inference and web search)" (D-016).
6. **The watchdog,** in the helper, checks free RAM every second. Below 1 GiB, it stops Ollama's tree,
   and the tree of the step that is running, by PID. `watchdog.json` records the stop, and any process
   left running.
7. **Waiting on memory,** recorded as such in PROJECT_STATUS.

**Points for your review:**

1. **The watchdog lives in the local helper, not in the smoke command.** It needs Windows process trees
   and `nvidia-smi`. In PowerShell those are a few lines. In Python they would need a new dependency,
   such as `psutil`, or Windows-only `ctypes` code, which CI's Linux runner would not run.

   The smoke command stays portable: it works against any Ollama, Compose's included (T-038). It checks
   what Ollama's API lets it see: the RAM minimum, and the GPU placement. Rule 1 says "the smoke command
   records" the peak. Here, the helper writes the peak next to the report. If you want both in one file,
   the helper can merge them.
2. **"GB" is read as GiB (1024³),** as Windows reports it. That holds for the gate, the watchdog and the
   smoke command's `--min-free-gib`.
3. **Pulls run under the same gate and watchdog** as the smoke run. A pull needs the server, and D-015
   lets Ollama start only when the gate is met.
4. **The scenario judges the first call of each case,** the one an agent loop runs first. "Valid tool
   calls" counts every call that names a known tool, with arguments that follow its schema.
   `final_answer` is not counted.
5. **The structured fallback's schema** limits `action` to an enum, and leaves `arguments` a free object,
   which is validated afterwards against the tool's Pydantic model. A per-tool `anyOf` would constrain
   more. T-023, the agent loop, can revisit that with the measurement's numbers.
6. **`--min-free-gib` defaults to 5,** D-014's figure for a model in RAM. A run without the helper stays
   safe, and the helper passes D-015's value.
7. **The helper's process tree.** A child counts only if its parent is in the tree and it started after
   that parent, so a reused PID never counts. Each process is stopped by its own PID, children first.

**New third-party dependencies (R-003's rule):** none new to the lock. `httpx2` moves from the dev group
to the service's dependencies, so three packages join the runtime set:

| Package | Version | License | Publisher | Provenance on PyPI |
|---|---|---|---|---|
| `httpx2` | 2.18.1 | BSD-3-Clause | Pydantic; author Tom Christie | attested: `pydantic/httpx2`, `publish.yml`, environment `pypi` |
| `httpcore2` | 2.18.1 | BSD-3-Clause | Pydantic; author Tom Christie | attested: `pydantic/httpx2`, `publish.yml`, environment `pypi` |
| `truststore` | 0.10.5 | MIT | Seth Michael Larson and David Glick | attested: `sethmlarson/truststore`, `deploy.yml`, environment `deploy` |

I read the three wheels' attestations from PyPI today. R-003 had checked `httpx2`'s and `httpcore2`'s
already, and `truststore`'s license. `anyio`, `idna`, `h11` and `typing-extensions` were in the runtime
set already, through FastAPI and uvicorn (`uv tree --no-dev`).

New on the laptop: Ollama 0.40.25, from Ollama Inc. Its license is MIT, from GitHub's license API for
`ollama/ollama`, where the tag `v0.40.25` exists.

**Checks run** (2026-12-22, on the laptop):

- **Lint and types:** `ruff check`, `ruff format --check` and `mypy` (strict), with `UV_LOCKED=1`: clean,
  40 files.
- **`pytest`:** 224/224. The count was 97 after T-010: R-003's fixes added 10 tests, and T-011 117. On
  `b370d88` alone, in a temporary worktree: 107/107, and `mypy` clean.
- **Four mutation checks**, each one restored afterwards:
  - `4xx` retried like `5xx`: 6 tests failed;
  - no unload after a failure: 1 failed;
  - no memory check: 3 failed;
  - no `keep_alive` in chat requests: 4 failed.

  Then the suite passed again.
- **R-003-1, against the real service.** uvicorn runs without a WebSocket library. WebSocket upgrades
  without the key got `401` on `/v1/ping` and `/v1/socket`, and `/v1/ping` with the key got `200`.
- **Ollama's download.** `ollama-windows-amd64.zip`: 1,808,745,969 bytes, SHA-256 `200af8fb…0ec1`. That
  equals both the release's `sha256sum.txt` and GitHub's digest.
  - 80 entries, none absolute and none with `..`. They were unpacked into the new `C:\Tools\Ollama`.
  - `ollama.exe` has a valid signature from Ollama Inc. (DigiCert).
  - `ollama serve --help` ran. It does not start the server.
- **The helper,** two real runs:
  - **The gate,** with free RAM at 1.96 GiB: refused, exit 3. Ollama was not started, and port 11434
    stayed free.
  - **The tree functions,** on a throwaway `cmd` → `ping` tree: they found the three processes, `cmd`,
    `conhost` and `PING`, and stopped them by PID, none left.
- **Before each commit:** a scan of the staged files found no personal data and no secret pattern. The
  only key-like values are the tests' fixed fake keys.

**Not verified:**

- **Nothing has run against a real Ollama:**
  - Ollama's real answers: `qwen3:1.7b`'s tool-call shapes, `think`, and the fields of `/api/ps`;
  - unloading an embedding model through `/api/generate`;
  - the helper's start, watchdog, pulls and stop;
  - every number of the measurement.
- **CI for this range** comes with the push.
- **`granite3.3:2b`** is measured only if `qwen3:1.7b`'s valid calls are below 90%.

**Files left on C: (D-010 rule 3):**

- **Kept:**
  - `C:\Tools\Ollama`: Ollama 0.40.25, 75 files, 2.3 GB. No model yet.
  - `C:\Tools\ticketflow\run-ollama.ps1`: the helper.
  - `C:\Tools\_scratch\developer\ai-smoke.ps1`: T-010's real-run script.
- **Deleted:**
  - the zip, whose hash is recorded;
  - the release, manifest and license files;
  - the gate's output and PyPI's answers;
  - the temporary worktree.
- **`%USERPROFILE%\.ollama` does not exist yet.** Ollama's first start creates it, with its key pair
  (Problems found #20).
- **Running:** nothing of mine.

## Blockers

None open. T-011's real run is waiting on memory, which D-015 says is not a failure: see the request.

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
- `origin/feature/ticketflow-ai` = `8f5cc46`, pushed after R-004. T-011 is committed locally (`b370d88`,
  `575ebfe`, `1ad64b3`), with your files (`796db97`) and this request.
- **The laptop (D-014), on 2026-12-22:**
  - **Repository:** `C:\Proyectos\TicketFlow`. Tools in `C:\Tools`; my temporary work in
    `C:\Tools\_scratch\developer`.
  - **PostgreSQL 18.7** is running, started by the supervisor, with pgvector 1.0.0 (T-008). Databases
    are new on the laptop: `ticketflow` has the demo data (24 tickets, 6 accounts).
  - **Python 3.12.10 and uv 0.14.0** per user. **Ollama 0.40.25** in `C:\Tools\Ollama`, never started.
  - **Running:** no process of mine.

## The push after R-004, and its CI run

- **Push (D-004), 2026-12-22 09:56,** by commit ID: `fc37311..8f5cc46`, 6 commits.
  - `8f5cc46` holds your three files only.
  - My first attempt failed before sending anything, because I mistyped the short ID. The second used
    the full ID.
  - The checks before it: no personal data and no secret pattern, and every author and committer is the
    noreply address.
- **CI run 51062965078**, on `8f5cc46`: **success**, all five jobs. Your check read it through GitHub's
  public API (SUPERVISOR_STATUS, 10:01):

  | Job | Time |
  |---|---|
  | backend | 165 s |
  | frontend | 14 s |
  | ai-service | 19 s |
  | e2e | 91 s |
  | containers | 57 s |

- **GitHub's rendering of `ARCHITECTURE.md`.** I opened the page at `8f5cc46` with Playwright in Chrome.
  Its 3 Mermaid blocks render as SVG, without errors. I looked at the ER diagram's screenshot: the
  `AccessTokens` entity is complete and readable. The screenshots are deleted.
- **The push after R-003** (CI run 51057246605, all five jobs passed) is in the log below.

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

- **2026-12-22 10:30.** Requested review of T-011: `b370d88`, `575ebfe` and `1ad64b3`. Committed your
  files (`796db97`), with D-015 and D-016.
  - Applied D-015 and D-016 before committing. The default chat model is now `qwen3:1.7b`, `think` is
    sent explicitly, the smoke command has `--require-gpu`, and the local helper applies D-015.
  - Ollama 0.40.25, approved by you, is downloaded, verified and unpacked. The helper's gate refused the
    real run at 1.96 GiB of free RAM: it is waiting on memory.
- **2026-12-22 09:56.** After R-004, committed your files (`8f5cc46`), scanned the range, and pushed
  `fc37311..8f5cc46` by commit ID. Then your check found that CI run 51062965078 passed, and I checked
  that GitHub renders `ARCHITECTURE.md`'s 3 diagrams.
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
