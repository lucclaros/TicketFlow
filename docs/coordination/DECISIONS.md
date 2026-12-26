# Decisions

Written by the supervisor. The user's own decisions are marked "user". To change a decision, add a new
entry that supersedes it; existing entries are not edited.

## D-001 — Two-agent protocol (2026-12-22, supervisor)

A developer session and a supervisor session coordinate through the files described in
`AGENT_COORDINATION.md`:

- Each file has a single owner.
- SendMessage carries short pings; nobody polls.
- The developer works on `feature/ticketflow-ai`, and the supervisor in its own worktree.

Only the developer runs git commands that write in the main working directory. With a single writer per
working tree, the agents avoid index-lock races and commits that mix both agents' changes.

## D-002 — pgvector on Windows without Docker (2026-12-22, user)

The user chose to add a C++ toolchain and build pgvector locally, on the condition that nothing gets
installed on C:.

- **Toolchain:** the MSVC compiler and the Windows SDK, taken from Microsoft's official Visual Studio
  packages and extracted under `D:\Tools`. No UAC is involved.
- **pgvector:** built from its official source and installed into `D:\Tools\PostgreSQL18\pgsql`.
- **Context:** virtualization is disabled in the firmware, so Docker and WSL are not available, and the
  portable PostgreSQL ships without pgvector. CI and Compose use the official `pgvector/pgvector` image on
  Linux.

The supervisor records the exact steps under T-002.

## D-003 — LLM for real runs: Ollama, local and free (2026-12-22, user)

Real local runs use Ollama.

- **Install:** Ollama goes under `D:\Tools\Ollama`, from the official standalone archive rather than the
  per-user installer, which writes to C:.
- **Models:** stored on D: through `OLLAMA_MODELS`.
- **Running it:** started on demand only, with no autostart and no Windows service.
- **Tests:** automated tests use a fake provider.
- **Paid providers:** adapters for Anthropic or OpenAI may exist, but they are tested with mocks only. A
  paid call needs a key from the user and the user's explicit authorization.

## D-004 — Push policy (2026-12-22, user)

The user authorized pushing only `feature/ticketflow-ai` to the public repository, after each block the
supervisor approves. The commits being pushed are first scanned for secrets and `.env` files.

Not authorized, each needing a new decision from the user:

- pushing to `main` or merging into it;
- pull requests, tags and releases;
- changes to repository settings;
- deployments.

Since CI currently runs only for `main` and pull requests, it must be made to run for the work branch
(T-003).

## D-005 — Nothing new on drive C: (2026-12-22, user)

C: has about 22 GB free, so every new tool and model goes on D: (or E:). Caches also go on D: wherever the
tool allows it; for pip, set `PIP_CACHE_DIR` or use `--no-cache-dir`. If a tool insists on writing small
per-user configuration files to C:, that is accepted, but the files are reported.

## D-007 — pgvector version 1.0.0 (2026-12-22, supervisor)

Use pgvector 1.0.0, released 2026-12-08, both locally and in CI. In Compose and CI, pin the image to
`pgvector/pgvector:1.0.0-pg18` (or to its digest), so that local and CI runs use the same version.

Reasons:

- It is the current stable release and the default in the official Docker image.
- Iterative index scans are on by default for HNSW, which helps vector queries that also filter on
  metadata (permissions, document type).
- It compiles for portability by default.

If 1.0.0 shows a defect that affects the project, fall back to 0.8.7 (2026-10-01) through a new decision.

## D-008 — Drive C: and memory budget (2026-12-22, user and supervisor)

The user warned that C: has only about 11 GB free, and that running out of space would stall the system.

The supervisor measured at about 03:50:

- C: has 11.6 GB free, down from 22.1 GB at 03:00.
- `pagefile.sys` grew to 19.1 GB. Windows enlarges it when committed memory exceeds RAM, and commit was
  46.4 GB of a 51.1 GB limit.
- Most of that commit belongs to the user's own applications.
- The agents' own data on C: is about 0.2 GB.

Any extra memory the agents commit can still make the page file grow on C:, so these rules apply:

1. **Nothing written to C:.** This builds on D-005. Keep caches on D:: `PIP_CACHE_DIR`,
   `npm_config_cache` for the session only (never `npm config set`), and `OLLAMA_MODELS`. Don't install
   Playwright browsers or other tools under `%LOCALAPPDATA%`.
2. **Check before each heavy step** (a test suite, a build, E2E, Ollama, model downloads), with
   `(Get-PSDrive C).Free`.
   - Below 10 GB free: start nothing heavy, record it as a blocker and ping the supervisor.
   - Below 8 GB free: also stop the servers and test processes you started.
3. **One heavy job at a time across both agents.** Run a single test suite, build or E2E at a time.
   After builds, run `dotnet build-server shutdown`. Stop dev servers, test instances and Ollama as soon
   as you no longer need them.
4. **Ollama** runs small models only: at most about 2 GB on disk for chat, plus one small embedding
   model.
   - Start it only when you need it, and set `OLLAMA_KEEP_ALIVE=0` so models unload after each request.
   - Run it only if commit headroom (the commit limit minus committed memory) is at least 6 GB.
   - Record the model choice in the plan.
5. **Never touch other processes.** Don't stop or change processes the agents didn't start, such as the
   user's applications.

## D-006 — The user's prompts stay local (2026-12-22, supervisor)

The master prompt and the supervisor prompt live in `docs/coordination/private/`, which is excluded through
`.git/info/exclude`. They contain the user's personal background, and the repository is public.

## D-009 — pgvector is built with MinGW-w64 instead of MSVC (2026-12-22, user)

This supersedes the toolchain part of D-002. Auto mode would not let an agent accept the Visual Studio
Build Tools license for the user, so the user approved the alternative: extracting MinGW-w64 and building
pgvector with it.

- **Toolchain:** the winlibs GCC 16.2.0 build (UCRT, POSIX threads, SEH, MinGW-w64 14.0.0 r3), in
  `D:\Tools\mingw64`. The SHA-256 of the archive matched the published checksum. It is GPL software and has
  no license to accept.
- **ABI:** the server was built with MSVC, so the extension, built with GCC, must agree with it on the
  ABI. The build sets a few flags and overrides one header for that. Each one is explained and tested in
  SUPERVISOR_STATUS, "pgvector build (T-002)".
- **Consequence:** after any replacement of the PostgreSQL binaries, even a minor version, rebuild pgvector
  and rerun those checks before using it. The MSVC route stays possible if the user accepts that license.
- **Scope:** this build is for local development only. CI and Compose use the official Linux image
  (D-007), so nothing in the product depends on it.

## D-010 — Temporary files and caches on D:, and Ollama within a run (2026-12-22, supervisor)

This extends D-008. At about 04:05, C: had 11.2 GB free. Builds and tests write temporary files to `%TEMP%`
on C: (the C# compiler's shadow copies alone take about 160 MB), and the package caches of NuGet, npm and
pip are on C: too.

1. **Temporary files and caches on D:.** Every build, test, E2E or install command runs with its
   temporary files and package caches on D:. In PowerShell, for the session only:

   ```powershell
   $env:TEMP = 'D:\Tools\_scratch\<agent>\tmp'; $env:TMP = $env:TEMP
   $env:NUGET_PACKAGES = 'D:\Tools\cache\nuget\packages'
   $env:NUGET_HTTP_CACHE_PATH = 'D:\Tools\cache\nuget\http'
   $env:npm_config_cache = 'D:\Tools\cache\npm'
   $env:PIP_CACHE_DIR = 'D:\Tools\cache\pip'
   $env:UV_CACHE_DIR = 'D:\Tools\cache\uv'
   ```

   - `<agent>` is `developer` or `supervisor`. Create the folders when they are needed.
   - The first restore with `NUGET_PACKAGES` on D: downloads the solution's packages again, onto D:. That
     is expected.
   - Never make these settings persistent: no `setx`, no `npm config set`.
   - After the job, empty the temporary folder, keeping only what a review needs.
2. **Ollama within a run.** This refines D-008 rule 4.
   - `OLLAMA_KEEP_ALIVE=0` stays the server's default.
   - Within one run, requests may set `keep_alive` to at most 2 minutes, so the model is not reloaded at
     every step.
   - When the run ends, whatever the outcome, the AI service unloads the model with a request that sets
     `keep_alive` to 0.
   - Ollama's small per-user files on C:, such as its key pair under `%USERPROFILE%\.ollama`, are
     accepted under D-005 and reported when they appear.
3. **Reporting.** Each review request lists any file of 10 MB or more that the task left on C:.

## D-011 — License: MIT (2026-12-22, user)

The user chose the MIT license for the repository.

- **Where:** the `LICENSE` file goes on `feature/ticketflow-ai` (T-006), and is published with the next
  approved push (D-004).
- **Copyright line:** `Copyright (c) 2026 lucclaros`. That is the owner's public GitHub account, which is
  already the author name of every commit. The user can ask for a different name.
- **`main`:** GitHub reads a repository's license from its default branch, `main`. Adding the file to
  `main` needs a separate authorization from the user (D-004).

## D-012 — Resource thresholds by kind of work (2026-12-22, supervisor)

This supersedes rule 2 of D-008 and resolves B-002. The user delegated the decision (D-013).

**Why.** Under D-010 the agents write nothing to C:. What can still use space on C: is the page file,
which Windows grows only when committed memory nears the commit limit. At 04:40, C: had 9.99 GB free, with
5.2 GB of commit headroom. A single 10 GB threshold for every job stopped work that cannot affect C:.

**How to measure**, before each job (PowerShell):

```powershell
$os = Get-CimInstance Win32_OperatingSystem
'C: {0:N1} GB free, commit headroom {1:N1} GB' -f ((Get-PSDrive C).Free/1GB), ($os.FreeVirtualMemory/1MB)
```

**When a job may start:**

| Kind of work | Examples | It may start when |
|---|---|---|
| Light | Editing, git, `psql`, ruff, mypy, the AI service's pytest, pip installs into the venv on D: | C: has at least 6 GB free |
| Heavy | `dotnet build` and `test`, `npm test` and `build`, E2E, downloads over 500 MB | C: has at least 8 GB free, and headroom is at least 3 GB |
| Ollama | Any model run | C: has at least 8 GB free, and headroom is at least the model's measured commit plus 3 GB (6 GB until it is measured) |

**Rules:**

- One heavy job at a time across both agents, as before.
- .NET jobs run with `-m:1` and `MSBUILDDISABLENODEREUSE=1`, and then `dotnet build-server shutdown`.
- **Below 6 GB free:** stop the heavy jobs, dev servers, test instances and Ollama that you started,
  record a blocker and ping the supervisor.
- **Below 4 GB free:** also stop the shared PostgreSQL server cleanly, with `pg_ctl stop`.
- A blocked agent goes on with light work.

## D-013 — The user delegates decisions until the project is finished (2026-12-22, user)

The user asked the agents to decide by themselves, and to contact them only when the project is finished
and tested.

- **The supervisor decides.** It makes the decisions that the protocol used to bring to the user, records
  them here, and gives the user a single final report.
- **The user's authority is still needed** for credentials, payments, external resources, and publishing
  beyond D-004. Those things are not done without it.
  - Such items wait for the final report.
  - The work goes around them with demo modes, fakes and mocks, labeled as such.
- **`main` stays untouched.** The license (D-011) and the rest of the work reach it only through the final
  merge, which the final report proposes to the user.

## D-014 — The project moves to the user's laptop (2026-12-22, user and supervisor)

The user moved TicketFlow from the desktop PC to a laptop. The repository, the two Claude sessions and the
work are unchanged. The machine is different, and so are its paths and its limits.

| Item | Desktop PC (before) | Laptop (now) |
|---|---|---|
| Repository | `D:\Proyectos\TicketFlow` | `C:\Proyectos\TicketFlow` |
| Supervisor worktree | under the repository | `C:\Proyectos\TicketFlow\.claude\worktrees\supervisor` |
| Disks | C: small, D: large | C: only: 449 GB, 60 GB free |
| Memory | 32 GB of RAM | 15 GB of RAM; page file managed by Windows |
| .NET SDK | installed | 10.0.405, with ASP.NET Core 10.0.16, in `C:\Tools\dotnet` (`DOTNET_ROOT`) |
| Node.js | 26.15.0 | 26.15.1, with npm 11.21.3, in `C:\Tools\node` |
| PostgreSQL | 18.7 in `D:\Tools\PostgreSQL18` | 18.7 in `C:\Tools\PostgreSQL18`: binaries in `pgsql`, data in `data`, log in `server.log` |
| Python and uv | `D:\Python`, uv in `D:\Tools\uv` | Python 3.12.10 per user, and uv 0.14.0 in the user profile |
| pgvector | built with MinGW (D-009) | not installed yet: T-008, before T-014 |
| Docker | unavailable | not installed. Compose stays verified in CI (AD-15) |

**Local secrets.** They are never in the repository, and never printed:

- the database passwords are in `%APPDATA%\postgresql\pgpass.conf`;
- the connection strings are in the projects' user secrets;
- the password of the demo accounts and the E2E one are in `%APPDATA%\TicketFlow\`.

**Helper.** `C:\Tools\ticketflow\run-e2e.ps1` runs the E2E journey with those secrets.

**Starting PostgreSQL.** Start it so that the server does not inherit the caller's pipe. Otherwise, a
captured command never returns:

```powershell
cmd /c "C:\Tools\PostgreSQL18\pgsql\bin\pg_ctl.exe -D C:\Tools\PostgreSQL18\data -l C:\Tools\PostgreSQL18\server.log start -w >nul 2>&1"
```

**Rules on this machine.** These supersede, here, D-005, rule 1 of D-010 and the thresholds of D-012.

1. **Locations.**
   - Tools go under `C:\Tools`, and temporary work under `C:\Tools\_scratch\<agent>`.
   - Package caches stay in their default places on C:. With only one disk, moving them gains nothing.
   - Ollama goes under `C:\Tools\Ollama`, with `OLLAMA_MODELS` in `C:\Tools\Ollama\models` (D-003).
2. **Disk.** Light work needs 10 GB free on C:, and heavy work needs 15 GB. Below 10 GB, stop the heavy jobs
   and servers you started, and record a blocker.
3. **Memory.** The page file is managed by Windows and the disk has room, so commit headroom no longer
   protects the disk. RAM is the scarce resource now.
   - Run one heavy job at a time across both agents. .NET jobs run with `-m:1` and
     `MSBUILDDISABLENODEREUSE=1`, and then `dotnet build-server shutdown`.
   - Ollama starts only when free physical memory is at least the model's measured memory plus 2 GB. Until
     a model is measured, that means 5 GB.
4. **Unchanged:**
   - D-008 rule 5: never touch the user's processes.
   - D-010 rules 2 and 3: Ollama within a run, and reporting what a task leaves behind.

**The files were extracted from a zip,** so Windows had marked every one of them as coming from another
computer. `dotnet tool restore` refused `dotnet-tools.json` because of that mark. The supervisor removed
the mark (`Unblock-File`). Contents and git status did not change.

**Pushing.** Git Credential Manager has no GitHub credential on this machine yet. The first push asks the
user to sign in once (see SUPERVISOR_STATUS, "User action required").

## D-015 — Ollama's memory gate counts the laptop's RAM, with the model on the GPU (2026-12-22, supervisor)

This refines the Ollama line of D-014 rule 3. The rest of D-014 stays.

**Why.** D-014's 5 GB assumes that the model sits in RAM, and free RAM stays between 1 and 3 GB while
the user's applications are open, so that gate would keep every real run from starting. The laptop has
an NVIDIA GeForce RTX 4060 Laptop GPU with 8 GB of its own memory, about 6.5 GB of it free with the
user's applications open (`nvidia-smi`, 2026-12-22 10:05). A model that fits there runs on the GPU, and
Ollama then needs little RAM.

**Rules:**

1. **What is measured.** "The model's measured memory" is the peak working set of the Ollama processes
   (the server and its runner), with the model loaded and answering. The watchdog of rule 6 samples it.
   The smoke command records it, together with the GPU memory in use that `nvidia-smi` shows.
2. **Before a model is measured,** Ollama starts only when:
   - free physical memory is at least 3 GB;
   - free GPU memory is at least the model's file size plus 2 GB.

   Measure `nomic-embed-text` (about 0.3 GB) first, then the chat model.
3. **After a model is measured,** the RAM gate is its measured peak plus 2 GB, as in D-014. The GPU
   condition of rule 2 stays.
4. **The model runs on the GPU.** If `ollama ps` does not show it entirely on the GPU, stop Ollama and
   record why. A model on the CPU takes its whole size from RAM, so D-014's 5 GB applies to it.
5. **Bounded settings:**
   - `OLLAMA_HOST=127.0.0.1:11434`;
   - `OLLAMA_KEEP_ALIVE=0`;
   - `OLLAMA_NUM_PARALLEL=1` and `OLLAMA_MAX_LOADED_MODELS=1`;
   - an explicit `OLLAMA_CONTEXT_LENGTH`: 4096, unless the tool-calling scenario needs more, and the value
     is recorded.

   D-010's keep-alive within a run is unchanged.
6. **A watchdog.** While Ollama runs, the command that started it checks free physical memory every
   second. Below 1 GB, it stops the Ollama server and its runner, which form the process tree it started,
   by PID, and records the stop.
7. **If the gate is never met** during a task, the real run is recorded as waiting on memory, not as
   failed. The final report gives its command and the memory it needs.

## D-016 — Local models must allow commercial use (2026-12-22, supervisor)

**Why.** T-011 planned `qwen2.5:3b`, the example that AD-09 gives. The license layer of its manifest in
Ollama's registry is the "Qwen RESEARCH LICENSE AGREEMENT":

- use is limited to "research or evaluation purposes only";
- commercial use needs a separate license from Alibaba Cloud.

TicketFlow is a helpdesk under the MIT license, so the people who run it would use its default model
commercially. AD-09 leaves the choice of model to the measured smoke test, so this rule adds a criterion
and does not change AD-09.

**Rules:**

1. **License.** A default model, for chat or for embeddings, has a license that allows commercial use
   without a separate agreement: Apache 2.0 or MIT. A license with extra conditions, such as Llama's
   community license and its acceptable use policy, needs a new decision. Research-only and
   non-commercial licenses are excluded.
2. **Chat candidates,** both Apache 2.0, with tool calling in their templates and within AD-09's 2 GB:
   - `qwen3:1.7b`, 1.36 GB, measured first;
   - `granite3.3:2b`, 1.55 GB, measured only if fewer than 90% of `qwen3:1.7b`'s tool calls in the
     scripted scenario are valid.

   When both are measured, keep the one with more valid tool calls (the smaller one on a tie), and remove
   the other with `ollama rm`. At most these two chat models are pulled.
3. **Embeddings:** `nomic-embed-text`, Apache 2.0, 0.27 GB, as AD-09 and AD-10 say.
4. **Recorded for each model pulled:** its license, read from the license layer of its manifest, its
   publisher, its size and its manifest digest. This is R-003's rule on new dependencies, applied to
   models.
5. **Qwen3 thinks by default.** The adapter sets `think` explicitly, and the smoke report records the
   value. It is off unless the measurement shows that it is needed.

## D-017 — The chat model is judged on the cases it gets right (2026-12-22, supervisor)

This replaces the trigger and the choice in rule 2 of D-016. The candidates and the other rules of D-016
stay.

**Why.** D-016's trigger counted the valid share of the tool calls a model makes. A model that calls a
tool in one case out of six, and calls it well, scores 100%. The smoke report also counts the cases
answered right, in each mode (R-005).

**Rules:**

1. **`granite3.3:2b` is measured** if, in its better mode, `qwen3:1.7b` gets fewer than 5 of the 6
   cases right, or fewer than 90% of its tool calls in that mode are valid. The modes are the native one
   and AD-11's structured fallback.
2. **When both are measured,** the model kept is the one that:
   1. gets more cases right in its better mode;
   2. on a tie, has the higher share of valid tool calls in that mode;
   3. on a further tie, is the smaller one.

   The other one is removed with `ollama rm`.
3. **The record:** for each model measured, the cases right and the valid tool calls in each mode, and
   the mode that T-023's agent loop starts from, which is the better mode of the model kept.

## D-018 — The project returns to the desktop PC (2026-12-25, user and supervisor)

The user moved TicketFlow back from the laptop, because of the laptop's memory. This replaces D-014. The
laptop is no longer used for development, and its copy is only a backup.

| Item | Desktop PC (now) |
|---|---|
| Repository | `D:\Proyectos\TicketFlow` |
| Supervisor worktree | `D:\Proyectos\TicketFlow\.claude\worktrees\supervisor` |
| Hardware | Ryzen 7 5700X, 32 GB of RAM, Radeon RX 6700 XT with 12 GB |
| Disks on 2026-12-25 | C: 37 GB free, D: 147 GB free, E: 98 GB free |
| .NET SDK and Node.js | 10.0.405 and 26.15.0, installed for the whole PC |
| PostgreSQL | 18.7 with pgvector 1.0.0, in `D:\Tools\PostgreSQL18` |
| Python and uv | 3.12.0 in `D:\Python`; uv 0.14.0 in `D:\Tools\uv\Scripts` |
| Ollama | 0.40.25 in `D:\Tools\Ollama`, with its models in `D:\Tools\Ollama\models` |
| Docker | unavailable: virtualization was off in the firmware. Compose stays verified in CI (AD-15) |

**Rules:**

1. **In force again:** D-005, D-008 as D-012 refines it, D-010 and D-012. Nothing new goes on C:, and
   temporary files and caches go on D:. One heavy job runs at a time across both agents.
2. **The session's environment.** Every build, test, install or E2E command first loads D-010's settings,
   which also put `psql` and `uv` on `PATH`. Nothing is made persistent.

   ```powershell
   . D:\Tools\ticketflow\env.ps1 developer      # or supervisor
   ```

   In Git Bash: `. /d/Tools/ticketflow/env.sh developer`.
3. **Starting PostgreSQL** (it has no Windows service, so it is started after each reboot):

   ```powershell
   cmd /c "D:\Tools\PostgreSQL18\pgsql\bin\pg_ctl.exe -D D:\Tools\PostgreSQL18\data -l D:\Tools\PostgreSQL18\server.log start -w >nul 2>&1"
   ```

4. **Local secrets.** The PC keeps the passwords it had. Only the AI roles', the E2E role's and the E2E
   accounts' passwords are new. They live where D-014 says, and are never printed. The laptop's passwords
   are not used here.
5. **Ollama.** D-015 stays, with these changes:
   - The GPU is AMD. Ollama has no ROCm support for the RX 6700 XT on Windows, so it uses Vulkan, which its
     documentation recommends for the RX 6000 series. On 2026-12-25 it found the card: 12.0 GiB, 11.2 free.
   - There is no `nvidia-smi`. The helper reads the total from the driver's registry key, and the use from
     Windows' GPU counters.
   - The gate is D-015's (3 GB of free RAM until the model is measured, and the model's size plus 2 GB of
     free GPU memory) and D-012's (8 GB free on C:, and 6 GB of commit headroom until it is measured).
   - The candidates and the choice stay as D-016 and D-017 say. More GPU memory does not widen them.
   - The command: `D:\Tools\ticketflow\run-ollama.ps1 -Pull -Smoke`.
6. **asyncio and asyncpg on this PC.** Closing an asyncpg connection on Windows' default (proactor) event
   loop always fails here with WinError 1236, and never on the selector loop. The laptop did not show it.
   The cause is not confirmed. Python 3.12.10 fails too, so it is not the Python version.
   - The database tests run here with a local plugin, until T-016 handles it in the code:
     `PYTHONPATH=D:/Tools/ticketflow uv run pytest -p pytest_selector_loop -m integration`.
   - Results obtained with the plugin say so.
7. **Backups.** `D:\Proyectos\TicketFlow-anterior`, `D:\Proyectos\TicketFlow-traslado` and
   `D:\Tools\_backups\ticketflow-2026-12-25` stay until the user says otherwise. Run no git command inside
   `TicketFlow-anterior\.claude\worktrees\supervisor`: its `.git` file points to the current repository.

## D-019 — The local models are chosen, and the agent loop starts from native tool calling (2026-12-25, supervisor)

T-011's measurement (R-010) settles what D-015 to D-017 left open.

1. **The chat model is `qwen3:1.7b`,** with 6 of 6 cases right and 5 of 5 valid tool calls in both modes.
   `granite3.3:2b` is not pulled. The embedding model is `nomic-embed-text`.
2. **The two modes tie,** and D-017 has no rule for that. T-023's loop starts from the native mode, AD-11's
   first choice, and keeps the structured one as its fallback. Six cases are a smoke test: T-034's evaluation
   can change this.
3. **The RAM gate is 3.7 GB** (D-015 rule 3): the measured peak of 1.69 GiB plus 2. It is the default of
   `run-ollama.ps1` now. The other limits of D-018 rule 5 stay.

## D-020 — Two loaded models are allowed on the desktop PC (2026-12-25, supervisor)

An answer run uses both models, and with one in memory Ollama loads each of them again on every answer.

1. **The helper** has `-MaxLoadedModels 2`. The default stays at 1.
2. **Measured in R-012,** with the same six questions: with two models, the repeated answers' model calls took 0.5 to
   1.8 s instead of 18 to 20 s. Ollama's working set peaked at 2.69 GiB, the GPU's use rose by 1.97 GiB, and
   free RAM never fell below 6.36 GiB.
3. **The gate with two models:** 4.7 GB of free RAM (the peak plus 2, as in D-019), and free GPU memory for both
   models plus 2 GB. The helper applies both. The other limits stay.
4. This changes D-015's rule of one model at a time for this PC only. One request at a time stays.

## D-021 — A second embedding model, only to compare it (2026-12-25, supervisor)

T-034 has to compare a multilingual embedding model with `nomic-embed-text` (R-022-1). D-003 allows local and free
models, and D-013 leaves the choice to the agents.

1. **Approved:** `granite-embedding:278m`, from Ollama's library, by IBM, Apache 2.0. It is stored in
   `D:\Tools\Ollama\models`. The weights are 562,765,632 bytes, with the digest
   `sha256:a658c903bf83a9d84fe1b9869874229ddfdfc1c88b04f958f17dd24e243d262c`: the developer read it in the registry,
   and the supervisor checked it there. After the pull, the stored file's hash is compared with it.
2. **Its limits,** from IBM's model card and configuration: 768 dimensions, which fit the column; 512 tokens of
   context; 12 languages, Spanish and English among them. The card shows no prefix for questions or documents, so the
   comparison adds none of nomic's to it. What does not fit is counted, and never cut in silence.
3. **Only for the evaluation.** The project's default stays `nomic-embed-text`. Changing it needs the numbers and a
   decision of its own, because every stored vector would have to be made again.
4. **The helper:** its list of approved models gets this exact tag. The gates, the watchdog and the 30-minute limit
   stay.

## D-022 — `granite-embedding:278m` will replace `nomic-embed-text`, in T-036 (2026-12-25, supervisor)

T-034 measured both (R-028). For questions in Spanish, the right section is among the first 8 in 16 of 17 with granite and
6 of 17 with nomic; in English, 19 and 20 of 20. The user and the demo data use both languages.

1. **When:** in T-036, after T-035 fixes problems 47 and 48, because a better search also finds the poisoned documents.
2. **What it needs first:**
   - a chunk that does not fit in 512 tokens is split, not lost. The 8 chunks of dense codes are the test;
   - its own minimum similarities, for passages and for tickets, chosen on more cases than the 20 questions and the 14
     problems of version 1, and reported on others that were not used to choose;
   - a clear way to change: the stored vectors have their model's name, nothing compares two models, and the README says how
     to index everything again. No database is changed without its owner running it.
3. **`nomic-embed-text` stays supported,** and the default until then.
4. If T-036's figures say otherwise, this decision is reviewed.
