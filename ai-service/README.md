# TicketFlow AI service

A FastAPI service that does TicketFlow's AI work: retrieval over the knowledge base, grounded answers and
the support agent. The TicketFlow API stays the system of record and the only caller: it decides who may
do what, and this service never reads tickets on its own (see `docs/ARCHITECTURE.md`, AD-01 and AD-02).

**Status:** the skeleton (T-010): settings, the service key, JSON logs and health. The model providers
arrive in T-011, and runs in T-013.

## Requirements

- Python 3.12
- [uv](https://docs.astral.sh/uv/) 0.14, which installs the locked dependencies from `uv.lock`

## Set up

From the repository root:

```powershell
cd ai-service
uv sync
```

Then create `.env`, which Git ignores, with a random service key. These commands write the key into the
file without displaying it:

```powershell
Copy-Item .env.example .env
$bytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$key = [Convert]::ToBase64String($bytes)
(Get-Content .env) -replace '^TICKETFLOW_AI_SERVICE_KEY=$', "TICKETFLOW_AI_SERVICE_KEY=$key" | Set-Content .env
Remove-Variable bytes, key
```

The TicketFlow API is configured with the same key once it calls the service (T-013).

## Run

```powershell
uv run ticketflow-ai
```

The service listens on <http://127.0.0.1:8090>. It reads `.env` from the current directory, and
environment variables win over the file.

| Endpoint | Access | Answer |
|---|---|---|
| `GET /health` | open | `{"status": "ok", "version": "0.1.0", "providers": {"chat": "fake", "embedding": "fake"}}` |
| `GET /v1/ping` | service key | `{"status": "ok"}`: the API uses it to tell a wrong key from a stopped service |

## Settings

Every setting comes from a `TICKETFLOW_AI_*` environment variable or from `.env`. `.env.example` lists
them all, and an empty value means the default.

| Variable | Default | Meaning |
|---|---|---|
| `TICKETFLOW_AI_SERVICE_KEY` | none: required | The key the API sends, 32 characters or more |
| `TICKETFLOW_AI_HOST` | `127.0.0.1` | Address to listen on. Any other address is logged as a warning |
| `TICKETFLOW_AI_PORT` | `8090` | Port |
| `TICKETFLOW_AI_LOG_LEVEL` | `INFO` | `DEBUG`, `INFO`, `WARNING` or `ERROR` |
| `TICKETFLOW_AI_DOCS_ENABLED` | `false` | `true` serves `/openapi.json` and its viewer at `/docs` |
| `TICKETFLOW_AI_CHAT_PROVIDER` | `fake` | `fake` or `ollama` (T-011) |
| `TICKETFLOW_AI_EMBEDDING_PROVIDER` | `fake` | `fake` or `ollama` (T-011) |

Invalid settings stop the service with exit code 2 and a message that names each variable and its
problem, without repeating the value.

## Security

- **Service key.** Every path under `/v1` needs `Authorization: Bearer <service key>`. The check runs
  before routing, so unknown paths and routes added later answer `401` too. The key is compared in
  constant time: both sides are SHA-256 digests compared with `hmac.compare_digest`.
- **Loopback by default.** Only this machine can reach the service unless `TICKETFLOW_AI_HOST` says
  otherwise.
- **Errors** are [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) problem details with a `code` and the
  request ID, as in the TicketFlow API. They never repeat what the client sent, and a `500` carries no
  exception details.

## Logs

One JSON object per line on standard output, uvicorn's lines included:

```json
{"time": "2026-12-22T12:00:39.601Z", "level": "INFO", "logger": "ticketflow_ai.access", "message": "GET /v1/ping 200", "requestId": "5dd4a615b73840d6b3c1336906ced586", "method": "GET", "path": "/v1/ping", "status": 200, "durationMs": 2.6}
```

- **Request ID.** It comes from the `X-Request-ID` header when the value is 1 to 128 letters, digits,
  `.`, `_`, `:` or `-`, starting with a letter or digit. That covers UUIDs, W3C trace IDs and ASP.NET Core
  trace identifiers. Otherwise the service makes one. Either way, the response returns it in
  `X-Request-ID`.
- **No secrets.** Access lines have the method, the path without its query string, the status and the
  duration: never headers, query strings or bodies. Uvicorn's own access log, which includes query
  strings, is off. HTTP client libraries (`httpx2`, `httpcore2`) keep only warnings, because they log full
  URLs.
- **Redaction, a second line of defense.** Even if some code logs a secret by mistake, the formatter
  hides the service key, the credentials of the request being handled (`Authorization` and
  `X-Run-Token`) and anything shaped like a bearer token.
- **Health checks** are logged at `DEBUG` level, because they are frequent and say little.

## Checks

The same checks run in the CI job `ai-service`:

```powershell
uv sync --locked
uv run --locked ruff check
uv run --locked ruff format --check
uv run --locked mypy
uv run --locked pytest
```

The tests use FastAPI's test client, through `httpx2`, and call no real external service. One of them
sends requests that carry known key, token, query and body values, makes the application log some of
them by mistake and fail with the key in its error, and then checks that none of those values appears in
the logs.

## Layout

```text
src/ticketflow_ai/
  __main__.py         Entry point: settings, logs, uvicorn
  app.py              create_app(settings)
  settings.py         Settings and their error messages
  security.py         The service key middleware
  request_context.py  Request IDs, access lines, 500 answers
  logs.py             JSON formatter and redaction
  errors.py           Problem details
  routes/             /health and /v1
tests/                pytest, one file per module
```
