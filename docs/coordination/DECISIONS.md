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

## D-006 — The user's prompts stay local (2026-12-22, supervisor)

The master prompt and the supervisor prompt live in `docs/coordination/private/`, which is excluded through
`.git/info/exclude`. They contain the user's personal background, and the repository is public.
