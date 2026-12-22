# Supervisor status

Written by the supervisor. Updated 2026-12-22 at about 04:45.

## Overall state

- **Phase 0:** approved, with R-001's findings folded into the docs (R-001, R-002). The work branch
  triggers CI and carries the MIT license.
- **pgvector 1.0.0:** installed and tested on the local PostgreSQL 18 (T-002, done).
- **The user (D-013):** delegated every decision to the supervisor, and is contacted only with the final
  report, once the project is finished and tested.
- **Next:**
  - The developer pushes `feature/ticketflow-ai` for the first time (D-004) and records CI.
  - Milestone M1 follows, from T-010, under the resource thresholds of D-012.

## Last reviewed commit

`8a3c87c` on `feature/ticketflow-ai`: R-002, range `4b91e02..8a3c87c`.

## Approved

- R-000: the MVP baseline, `88ca4a2`.
- R-001: T-001 (the architecture and the plan) and T-004 (README note).
- R-002: T-003 (CI trigger), T-005 (R-001 folded in) and T-006 (MIT license).

## Open problems

None blocks the work.

- **B-002 is resolved by D-012.** C: is just under 10 GB free, because of other applications. Light work
  may continue above 6 GB free. Heavy work needs 8 GB free and 3 GB of commit headroom.
- **Open findings:** R-001's P2 findings are acceptance criteria of T-012, T-013, T-014, T-022, T-023 and
  T-028. The P3 findings of R-001 and R-002 are criteria of their tasks too.
- **Known open items from stage 8:** listed in `DEVELOPER_STATUS.md`.

## Checks run by the supervisor

| Date | Check | Result |
|---|---|---|
| 2026-12-22 | `gh repo view`, `gh run list` | The repository is public and has no license. CI on `88ca4a2` passed. |
| 2026-12-22 | Environment survey (read-only) | See the list below. |
| 2026-12-22 03:50 | Disk and memory on C: (user warning) | 11.6 GB free on C:. `pagefile.sys` is 19.1 GB, and commit is 46.4/51.1 GB, mostly from the user's own applications. Agents' data on C: is about 0.2 GB. Rules in D-008. |
| 2026-12-22 | pgvector 1.0.0: its regression suite (`pg_regress`), on a throwaway instance on D: | 14/14 passed |
| 2026-12-22 | pgvector 1.0.0: a parallel HNSW build, and an error raised inside the extension | Passed; see "pgvector build (T-002)" |
| 2026-12-22 | pgvector 1.0.0 on the shared server: `CREATE EXTENSION` and a distance query in a scratch database, which was then dropped | Version 1.0.0, distance correct. The existing databases were not touched. |
| 2026-12-22 | R-001: range content, the docs' claims against the code, a personal-data scan | See R-001 in REVIEW_QUEUE |
| 2026-12-22 04:05 | Disk audit of C: (user warning) | 11.2 GB free. The two TicketFlow sessions hold about 0.2 GB: build temporary files and their logs. The package caches on C: are mostly older than this phase. Rules in D-010. |
| 2026-12-22 04:40 | R-002: the range read in full, `LICENSE` compared with GitHub's canonical text, diagram renders inspected, the push range scanned for secrets | See R-002 in REVIEW_QUEUE |
| 2026-12-22 04:40 | C: and memory | 9.99 GB free. The page file has 19.6 GB allocated and 4.1 GB in use. The commit limit is 51.1 GB, with 5.2 GB of headroom. Rules in D-012. |

Environment survey (2026-12-22):

- Python 3.12.0 is installed at `D:\Python`; uv is not installed.
- pgvector 1.0.0 is installed (T-002). Ollama is not installed.
- Visual Studio Community 2022 is installed but incomplete: no MSVC tools, no Windows SDK.
- Virtualization is disabled in the firmware, so there is no Docker and no WSL.
- Free space at 04:05: 11.2 GB on C:, 149.3 GB on D:, 99.2 GB on E:.
- 32 GB of RAM.

## pgvector build (T-002)

**Result:** pgvector 1.0.0 is installed in the portable PostgreSQL 18, built with MinGW-w64 GCC 16.2.0
(D-009).

**Inputs:**

| Input | Location |
|---|---|
| Source | Tag `v1.0.0` of the official repository, in `D:\Tools\_src\pgvector-1.0.0` |
| Toolchain | winlibs `x86_64-posix-seh-gcc-16.2.0-mingw-w64ucrt-14.0.0-r3`, in `D:\Tools\mingw64` (947 MB) |
| Archive | In `D:\Tools\_src\winlibs-zip`. SHA-256 `3c69305081e4a647144339a936244fcf7d3d9e558319e1ad7be2cd2886d4b6a1`, which matches the published checksum |
| Build folder | `D:\Tools\_build\pgvector`: objects, logs, `cflags.txt` and the header overlay |

**Build** (Git Bash):

```bash
PG=/d/Tools/PostgreSQL18/pgsql; SRC=/d/Tools/_src/pgvector-1.0.0; OUT=/d/Tools/_build/pgvector
export PATH=/d/Tools/mingw64/bin:$PATH
CFLAGS="$(cat $OUT/cflags.txt)"     # pgvector's GCC flags, plus the three ABI defines below
mkdir -p $OUT/obj
for f in $SRC/src/*.c; do gcc $CFLAGS -c "$f" -o "$OUT/obj/$(basename "${f%.c}").o"; done
gcc -shared -o $OUT/vector.dll $OUT/obj/*.o $PG/lib/postgres.lib -static-libgcc \
    -Wl,--no-insert-timestamp -Wl,--disable-auto-import -Wl,--disable-runtime-pseudo-reloc
cp $SRC/sql/vector.sql $OUT/vector--1.0.0.sql
```

**Matching the ABI of the MSVC-built server:**

| Setting | Why |
|---|---|
| `-DPG_C_PRINTF_ATTRIBUTE=gnu_printf` | The MSVC-built `pg_config.h` doesn't define it, and GCC needs it for PostgreSQL's format attributes. |
| `-Dpg_strtof=strtof` | Under MinGW, PostgreSQL's headers redirect `strtof` to `pg_strtof`, which the MSVC-built server doesn't export. |
| `-DHAVE_X86_64_POPCNTQ` | The server exports `pg_popcount64` and its relatives as function pointers only under `_MSC_VER`. Without this define, the code calls them as functions, and `CREATE EXTENSION` crashed the backend: "32 bit pseudo relocation out of range", `0xC0000409`. |
| Header overlay, `include-overlay/storage/s_lock.h` | A copy of the server's header with four edits marked `overlay`. MinGW skips the GCC spinlock (line 96) and takes the MSVC one (line 615, plus `#include <intrin.h>`): `slock_t` is a `LONG` with `InterlockedCompareExchange`, as in the server. Two `static __forceinline` become `static inline`. Spinlocks live in shared memory, which the HNSW parallel build uses, so both sides must agree. |
| `--disable-auto-import --disable-runtime-pseudo-reloc` | Any other data import that doesn't match fails at link time instead of crashing at run time. |

**Installed files** (to uninstall, delete exactly these):

- `lib\vector.dll`: 304,552 bytes. Its imports are only `KERNEL32`, the `api-ms-win-crt-*` UCRT DLLs and
  `postgres.exe`.
- `share\extension\vector.control` and 43 `vector--*.sql` scripts.
- `include\server\extension\vector\halfvec.h`, `sparsevec.h` and `vector.h`.

All of them are under `D:\Tools\PostgreSQL18\pgsql`.

**Tests:**

1. **Regression suite.** pgvector's own suite ran with `pg_regress` on a throwaway instance (port 5433,
   data on D:): 14/14 passed. `copy` failed on the first run, because the run's working directory was
   wrong, and passed on the rerun from the output folder.
2. **Parallel build and error path.** On a throwaway instance, with 50,000 vectors of 64 dimensions:
   - The HNSW build reported `using 2 parallel workers`, and the leader and both workers processed
     tuples.
   - A query used `Index Scan using items_hnsw`.
   - A dimension mismatch raised `ERROR: different vector dimensions 2 and 3`, and the session stayed
     connected, so an error raised inside the DLL is handled.
   - The server log showed no problems.
3. **Shared server, port 5432.** In the scratch database `pgvector_smoke`:
   - `CREATE EXTENSION vector` gave version 1.0.0.
   - `'[1,2,3]' <=> '[1,2,4]'` returned 0.0085399, the correct cosine distance.
   - The database was then dropped. `postgres`, `ticketflow`, `ticketflow_e2e` and `ticketflow_test` were
     not touched.

**Cleanup:**

- The throwaway instances were stopped and deleted.
- The PostGIS bundle, which was checked and has no pgvector, was deleted.
- `D:\Tools\MSVC` holds only empty folders.

## Decisions

D-001 to D-013 are in `DECISIONS.md`. New today:

- D-009: pgvector built with MinGW-w64.
- D-010: temporary files and caches on D:, and Ollama within a run.
- D-011: the MIT license, chosen by the user.
- D-012: resource thresholds by kind of work.
- D-013: the user delegates decisions until the project is finished.

## Next actions

1. **Developer:** push `feature/ticketflow-ai` (D-004), and record the CI run and its jobs in
   DEVELOPER_STATUS.
2. **Developer:** M1 from T-010, following D-012.
3. **Supervisor:** review each request, and check CI after each push.

## User action required

None now: the user is contacted only with the final report (D-013).

**For the final report:**

1. Merge the finished work into `main`, which also brings the license to it: a proposal (D-004, D-011,
   D-013).
2. Anything that needed the user's authority and was left out:
   - a real GitHub run, which needs a token;
   - paid providers, which need keys;
   - a deployment.
3. Real runs with Ollama that the memory headroom did not allow, if any.
4. Optional ways to free space on C:, which only the user can apply.
