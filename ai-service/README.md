# TicketFlow AI service

A FastAPI service that does TicketFlow's AI work: retrieval over the knowledge base, grounded answers and
the support agent. The TicketFlow API stays the system of record and the only caller: it decides who may
do what, and this service never reads tickets on its own (see `docs/ARCHITECTURE.md`, AD-01 and AD-02).

**Status:** the skeleton (T-010), the model layer (T-011), runs (T-013) and the ingestion worker
(T-015): settings, the service key, JSON logs, health, the `fake` and `ollama` providers, the paid
providers' adapters (T-030, tested with mocks only), the [MCP server](#mcp-server) (T-031), the smoke
command that measures the local models, `analyze` runs, and the worker that chunks and embeds the
knowledge base.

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

Then give the TicketFlow API the same key, as [AI runs](../README.md#ai-runs) in the root README shows.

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
| `POST /v1/runs` | service key and a run token | Runs one [run](#runs) and answers its outcome |
| `POST /v1/retrieval/search` | service key | The [passages](#retrieval) nearest to a question |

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
| `TICKETFLOW_AI_API_URL` | `http://127.0.0.1:5080` | The TicketFlow API, which runs read with their own token |
| `TICKETFLOW_AI_API_TIMEOUT_SECONDS` | `10` | Each request to the API, up to 120 |
| `TICKETFLOW_AI_CHAT_PROVIDER` | `fake` | `fake`, `ollama`, or a [paid provider](#paid-providers): `anthropic` or `openai` |
| `TICKETFLOW_AI_EMBEDDING_PROVIDER` | `fake` | `fake`, `ollama`, or `openai`, which is paid |
| `TICKETFLOW_AI_ANTHROPIC_API_KEY`, `TICKETFLOW_AI_OPENAI_API_KEY` | none | The key of each paid provider in use |
| `TICKETFLOW_AI_CHAT_INPUT_PRICE`, `TICKETFLOW_AI_CHAT_OUTPUT_PRICE` | none | The paid chat model's prices, in US dollars per million tokens |
| `TICKETFLOW_AI_CHAT_CACHED_INPUT_PRICE`, `TICKETFLOW_AI_CHAT_CACHE_WRITE_PRICE` | the input price | The same, for input read from the provider's cache and written to it |
| `TICKETFLOW_AI_EMBEDDING_INPUT_PRICE` | none | The paid embedding model's price |
| `TICKETFLOW_AI_CHAT_EFFORT` | `medium` | How much a paid chat model thinks: `low`, `medium`, `high`, `xhigh` or `max`. The model must support it |
| `TICKETFLOW_AI_OLLAMA_URL` | `http://127.0.0.1:11434` | Ollama's address |
| `TICKETFLOW_AI_CHAT_MODEL` | `qwen3:1.7b` | The chat model. For Ollama: Apache 2.0 or MIT, at most about 2 GB on disk (D-016) |
| `TICKETFLOW_AI_EMBEDDING_MODEL` | `nomic-embed-text` | The embedding model, with 768 dimensions. After changing it, reindex the documents and run the API's `tickets embed --all`: until then, old and new ones are not compared |
| `TICKETFLOW_AI_CHAT_THINK` | `false` | Sent as Ollama's `think` on every chat request. Qwen3 thinks unless told not to |
| `TICKETFLOW_AI_MODEL_TIMEOUT_SECONDS` | `120` | Each attempt of a model call, up to 600 |
| `TICKETFLOW_AI_MODEL_MAX_ATTEMPTS` | `3` | Attempts in all, 1 to 5 |
| `TICKETFLOW_AI_MODEL_KEEP_ALIVE_SECONDS` | `120` | How long Ollama keeps a model loaded after a request, 0 to 120 (D-010) |
| `TICKETFLOW_AI_DATABASE_URL` | none | The connection as the `ai` role, a `postgresql://` URL. The [worker](#ingestion-worker) needs it. Without it, the service runs and only the [search](#retrieval) answers `503` |
| `TICKETFLOW_AI_RETRIEVAL_MIN_SIMILARITY` | `0.6`, or `0.1` with the fake embeddings | Search results less similar than this are left out, 0 to 1 |
| `TICKETFLOW_AI_WORKER_POLL_SECONDS` | `5` | How often an idle worker looks for jobs, up to 300 |
| `TICKETFLOW_AI_JOB_TIMEOUT_SECONDS` | `900` | A job still running after this long is taken as stopped and claimed again, 60 to 7200 |
| `TICKETFLOW_AI_JOB_MAX_ATTEMPTS` | `3` | Claims of one job in all, 1 to 10 |
| `TICKETFLOW_AI_JOB_MODEL_WAIT_SECONDS` | `86400` | How long after it was queued a job may keep waiting for a model that cannot be reached, 60 to 604800 |

Invalid settings stop the service, or the worker, with exit code 2 and a message that names each
variable and its problem, without repeating the value.

## Models

Two interfaces in `llm/base.py`, `ChatModel` and `Embedder`, with these providers:

- **`fake`,** the default, and the only provider the tests use. Its chat model answers from a script and
  records every conversation it receives. Its embeddings hash each word to a position of a 768-number
  vector, so texts that share words are close.
- **`ollama`,** through Ollama's HTTP API with `httpx2`:
  - chat, with tools or with a JSON schema for the answer (`format`);
  - embeddings, with `nomic-embed-text`'s `search_document:` and `search_query:` prefixes;
  - `keep_alive` and `think` set on every request;
  - `truncate: false` and `shift: false` for chat, and `truncate: false` for embeddings: a text longer than
    the context fails instead of being cut, and so does an answer that fills it.
- **`anthropic`** (chat) and **`openai`** (chat and embeddings), over their official SDKs: see
  [Paid providers](#paid-providers).

Each call has a timeout per attempt. Timeouts, `429` and `5xx` answers are retried with exponential
backoff from 0.5 s, capped at 8 s, with full jitter, and a longer `Retry-After` is honoured. Connection
errors and other `4xx` answers are not retried. Errors name the provider, the model and the reason,
never the prompt or the answer.

Every call logs one `Model call` line with the provider, the model, the operation, the purpose, the
tokens, the latency, the attempts and the cost, which is 0 for local models. The line never holds text
from the conversation. A run also records the calls that failed, with their attempts, their error and what
the provider reported for them.

### Paid providers

**Every call costs money, and the text of tickets, comments and documents leaves this machine.** Use one only
with the authorization of whoever pays for the account and answers for that data. The adapters were tested
with mocked transports only: no request was ever sent to a provider, so make the first one a small one.

1. Put the key in `.env`, which Git ignores, or in the environment. Never in a command, whose history keeps
   it.
2. Choose the provider and the model, and copy the model's prices from the provider's price list. They are
   required, because the cost that the app shows comes from them, and nothing updates them. For example, with
   Anthropic's prices of December 2026:

   ```text
   TICKETFLOW_AI_CHAT_PROVIDER=anthropic
   TICKETFLOW_AI_CHAT_MODEL=claude-opus-5-6
   TICKETFLOW_AI_CHAT_INPUT_PRICE=4
   TICKETFLOW_AI_CHAT_OUTPUT_PRICE=20
   ```

3. Set a spending limit in the provider's console. The service has none of its own: a run has limits of calls,
   tokens and time, and the API limits how many runs a person starts.

- **What they keep.** OpenAI is asked not to store the answers. Each provider's own terms still apply:
  `claude-opus-5-6`, for one, requires 30 days of retention.
- **The SDKs' own variables are ignored,** such as `OPENAI_ORG_ID` and `ANTHROPIC_CUSTOM_HEADERS`.
- **Keys where they are used.** The worker only embeds, so it needs no chat provider's key.
- **Embeddings.** Changing the model needs a reindex (see the settings). Set
  `TICKETFLOW_AI_RETRIEVAL_MIN_SIMILARITY` as well: its default was tried with `nomic-embed-text` only.
- **Not counted:** a call that the run's time limit cuts short. The provider may still charge for it.
- **To go back,** set the providers to `ollama` or `fake`, and revoke the key.

## Smoke command

The smoke command measures the local Ollama models. It uses Ollama whatever the provider settings say,
and needs no service key:

```powershell
uv run ticketflow-ai-smoke --report report.json
```

1. It refuses to start when free physical memory is below `--min-free-gib`: 5 by default, D-014's
   figure for a model in RAM. Then nothing is sent to Ollama.
2. It reads Ollama's version, and checks that both models are pulled. It never pulls one.
3. **Embeddings:** three synthetic articles and a question. The nearest article must be the right one.
4. **Chat:** one question, answered without tools.
5. **Tool calling:** six synthetic cases, each in two modes. The first mode is Ollama's native tool
   calling. The second is AD-11's fallback: a JSON schema whose `action` is an enum of the tools. For
   each mode, the report counts the cases answered right and the valid tool calls. A valid call names a
   known tool, with arguments that follow its schema.
6. It records the latency and tokens of each call. Right after each model's first request, it records
   where `/api/ps` says the model sits: its memory, the part in GPU memory and the context length.
7. At the end, whatever happened, it unloads both models and reads `/api/ps` until they are gone.

`--chat-model` measures another model, and `--require-gpu` fails the run when a model is not entirely
in GPU memory (D-015). The exit code is 0 when the run completed, 1 when a step failed, 2 for invalid
settings and 3 when memory was too low. The report goes to standard output, or to `--report`. The usage
lines go to standard error.

On the development machine, a local helper outside the repository starts Ollama under D-015 and D-018
and runs this command. It checks free RAM and GPU memory first, and sets fixed settings. While Ollama runs, a watchdog
checks memory every second. At the end, the helper stops Ollama by PID. The measurements are in
`docs/PROJECT_STATUS.md`.

## Evaluation

`ticketflow-ai-eval` runs the synthetic cases of [evaluation/](evaluation/README.md) through the service's own code, with
the models of the settings. It needs no database and no TicketFlow API: a pool in memory answers the retriever's query, and
a test compares it with PostgreSQL.

```powershell
uv run ticketflow-ai-eval run --suite retrieval --suite similar --suite answers --suite analysis `
  --suite agent --suite agent-without-hint --out evaluation/reports/<name>
uv run ticketflow-ai-eval run --suite judge --answers evaluation/reports/<name>/answers-<model>.json `
  --out evaluation/reports/<name>
uv run ticketflow-ai-eval report evaluation/reports/<name>
```

- `run` writes one JSON file for each suite and model, as it goes. The defaults are the fake models: the report then says at
  its top that it measures nothing. With a paid provider in the settings, **it costs money**.
- `--min-similarity` tries another minimum for passages, `--repeat` runs every case several times, and `--time-limit` is
  180 s for each run.
- The exit code is 0 when it completed, 1 when a suite could not go on, and 2 for invalid settings or arguments.
- The real results, and what a reading of them corrects, are in [evaluation/reports/](evaluation/reports/README.md).

## Retrieval

`POST /v1/retrieval/search` embeds a question and answers the nearest chunks of the knowledge base:

```json
{"query": "When does the reset link expire?", "audiences": ["Staff", "Everyone"], "topK": 8}
```

- `query` has 1 to 500 characters, and `topK` is 1 to 20, 8 by default. `audiences` has no default: the
  TicketFlow API computes it from its user's role (AD-04).
- The answer is `{model, results}`, the best first. Each result has the chunk's and the document's IDs,
  `title`, `heading`, `page`, `text` and `similarity`, which is 1 minus the cosine distance.
- The audience filter is in the SQL query, so other chunks are never read. Only chunks embedded by the
  current embedding model are compared: after a change of model, documents must be reindexed.
- The default minimum of 0.6 is provisional. The evaluation's small `dev` split chooses 0.70 for `nomic-embed-text`, which
  loses more right sections on `test` than it gains in silence, so it stays (AD-10).
- A question without a letter or a digit finds nothing, and is not embedded.
- Questions must be in the documents' language: `nomic-embed-text` is meant for English. For 11 of 17 questions in Spanish of
  the evaluation, the right section is not among the first 8.
- Errors: `503` with `retrieval_not_configured`, `database_unavailable`, `model_unavailable` or
  `model_timeout`, and `500` for a model that refuses the request or answers something invalid. The logs
  never hold the question.

## Runs

The TicketFlow API's dispatcher sends each run to `POST /v1/runs` and waits for its outcome. The
request carries the service key in `Authorization`, and the run's delegated token in `X-Run-Token`:

```json
{"runId": "0193a5b0-...", "kind": "analyze", "ticketId": "0193a5b0-...",
 "audiences": ["Staff", "Everyone"], "categories": ["Hardware", "Software"], "timeLimitSeconds": 115}
```

`audiences` is what the run may read in the knowledge base. After `timeLimitSeconds`, the run stops the
model and ends as `timeout`, with its trace so far.

An `analyze` run suggests how to classify, solve and answer a ticket (P4.1):

1. It reads the ticket and its conversation from the API with the run's token, so it sees what the person
   who started it sees. Internal notes are never read. The model does not get the ticket's current category
   and priority, because the small one repeated them instead of judging.
2. It [searches](#retrieval) the 5 passages nearest to the ticket. It goes on without them when the
   knowledge base cannot be searched, and the trace says so.
3. It sends the model all of it as JSON, with the prompt saying that it is data, not instructions. Each
   message is labeled as the requester's or support's, without names. A password or a code that somebody
   wrote in the ticket is replaced with `[hidden]`, as in every text of a ticket that a run or the MCP
   server reads. Long texts are cut to a budget, and
   to a smaller one when they do not fit the model's context.
4. It checks the analysis: every field, a category among those sent, and citations of real sources. An
   invalid one gets one repair, and then the run fails with `model_output_invalid`.
5. It checks that no text asks for a password or a sign-in code, or offers to send one. The model gets the
   same single repair, without its first answer, because it copied it. What still asks is left out, with
   the reason in the trace: a fixed sentence takes the place of a summary, an intent or a reason to
   escalate. The check covers English and Spanish (`credentials.py`), and it can miss a request: a person
   still reads the draft before sending it.

`docs/api.md` describes the result's fields.

An `answer` run answers a question from the knowledge base (P3.2). It has no ticket, and does not read the
API:

```json
{"runId": "0193a5b0-...", "kind": "answer", "question": "When does the reset link expire?",
 "audiences": ["Staff", "Everyone"], "timeLimitSeconds": 115}
```

1. It [searches](#retrieval) the 8 nearest passages, and keeps the nearest that fit in 8,000 characters.
   With none, it abstains without calling the model.
2. It sends the model the question and the numbered sources, as JSON, so that a document's text cannot
   pass for something else. The prompt says that the sources are data, not instructions.
   When they do not fit the model's context, it tries again with the nearest half.
3. It checks the answer: it must cite at least one source, and only sources it was given, and it cannot ask for a
   password or a sign-in code. An invalid answer gets one repair, and after that the run abstains.

A password that the question states is replaced with `[hidden]` first.

Its result is `{answerable, reason, answer, sources}`, with the cited passages only. An abstention is a
success with a `reason`: `no_sources`, `not_in_sources` or `invalid_answer`.

A `triage` run is an agent that proposes what to do with a ticket (P5.2):

```json
{"runId": "0193a5b0-...", "kind": "triage", "ticketId": "0193a5b0-...",
 "audiences": ["Staff", "Everyone"], "categories": ["Hardware", "Software"],
 "assignees": [{"id": "0193a5b0-...", "openTickets": 3, "startedRun": true}],
 "tools": ["search_tickets", "classify_ticket"], "timeLimitSeconds": 115}
```

1. It reads the ticket and its conversation, once.
2. It asks the model for its next action, runs the tools that the model calls, and gives it their results.
   `tools.py` has them: five read, and the others propose an action on this ticket, for a person to approve. The
   API offers `create_github_issue` only when GitHub is configured and the ticket has no issue yet.
   What is wrong with a call goes back to the model as an error.
3. It ends when the model answers without calling a tool, or at a limit (`triage.py`).

Its answer also has `ticketVersion` and `proposals`. `docs/ARCHITECTURE.md` (AD-11) explains the choices.

The answer is `200` whether the run succeeded or failed: `{status, result, errorCode, steps, llmCalls,
ticketVersion, proposals}`.
`steps` is the trace, and `llmCalls` the usage of each model call, those that failed included. Neither holds the ticket's text, the
prompt or the model's words, except the searches of a `triage` run, in its trace. The logs have none. The `fake` provider counts words as tokens and costs nothing.

A failed run has `result` null and one of these `errorCode`s, which the API turns into its own
messages: `ticket_not_found`, `access_denied`, `api_unavailable`, `api_error`, `model_unavailable`,
`model_timeout`, `model_rejected`, `model_input_too_long`, `model_output_invalid`, `knowledge_base_unavailable`,
`agent_limit_reached` and `timeout`. Its last step says what failed, without
the API's or the model's text. A request without the token, or with a field the contract does not
have, gets `422`.

With the `fake` provider and no script, the model answers the simplest JSON that follows the schema,
so a run succeeds end to end without a model. An `answer` run then abstains.

## MCP server

`ticketflow-ai-mcp` lets an MCP client, such as Claude Desktop, read TicketFlow as you, through the TicketFlow API
and with your own access token (AD-12). It needs neither this service nor its `.env`: only the API running.

**The client sends what it reads to its model.** If the model is hosted, the text of tickets, comments and documents
leaves this machine. Use it with real data only if whoever answers for that data agrees.

| Tool | What it reads |
|---|---|
| `search_tickets` | Tickets by title or number, status, priority, category and assignment |
| `get_ticket` | One ticket, with its conversation (the latest 50 comments) and its history |
| `find_similar_tickets` | Tickets about the same thing |
| `search_knowledge_base` | Passages of the documents. The API needs the AI service for it |
| `list_ticket_options` | The statuses, priorities and categories |

All of them only read. They return neither people's names, except inside what people wrote, nor internal notes.

1. In TicketFlow, as support staff: the account menu, **Access tokens**, **Create token**. Copy it: it is shown once.
2. Give the client this command, with your own path:

   ```text
   uv --directory C:/path/to/TicketFlow/ai-service run --locked --no-dev --extra mcp ticketflow-ai-mcp
   ```

3. Give it these variables:

   | Variable | Default | Meaning |
   |---|---|---|
   | `TICKETFLOW_MCP_TOKEN` | none: required | Your personal access token, which starts with `tfp_` |
   | `TICKETFLOW_MCP_API_URL` | `http://127.0.0.1:5080` | The API. `https://`, unless it is this machine |
   | `TICKETFLOW_MCP_API_TIMEOUT_SECONDS` | `35` | Each request to the API, up to 120 |

**Claude Desktop.** Settings, Developer, Edit Config opens `claude_desktop_config.json`. Then quit the app completely
and open it again:

```json
{
  "mcpServers": {
    "ticketflow": {
      "command": "uv",
      "args": ["--directory", "C:/path/to/TicketFlow/ai-service", "run", "--locked", "--no-dev",
               "--extra", "mcp", "ticketflow-ai-mcp"],
      "env": { "TICKETFLOW_MCP_TOKEN": "tfp_..." }
    }
  }
}
```

The token stays in that file as plain text. Give it a short life, and revoke it when you stop using it.

**Claude Code.** With the token in the environment variable `TICKETFLOW_MCP_TOKEN`, this stores a reference to the
variable, not its value (the single quotes matter):

```powershell
claude mcp add --env 'TICKETFLOW_MCP_TOKEN=${TICKETFLOW_MCP_TOKEN}' --transport stdio ticketflow -- uv --directory C:/path/to/TicketFlow/ai-service run --locked --no-dev --extra mcp ticketflow-ai-mcp
```

**MCP Inspector,** to try the tools by hand. Start it with `npx @modelcontextprotocol/inspector`, and add a stdio
server with the same command and variables, or import Claude Desktop's file.

These steps follow each client's documentation of December 2026. The server was tried with the SDK's own client only.

If the token expires or is revoked, every tool says so. Wrong settings stop the server with exit code 2 and a message
on standard error, where its logs go too: a client shows them in its own log.

## Ingestion worker

A second command turns the knowledge base's documents into chunks with embeddings (P2.2). The
TicketFlow API stores each uploaded file and queues a job for it in `ai."IngestionJobs"`. The worker
does the rest, connected as the `ai` role (AD-03):

```powershell
uv run ticketflow-ai-worker
```

It needs `TICKETFLOW_AI_DATABASE_URL`, for example `postgresql://ticketflow_ai@localhost:5432/ticketflow`.
Without a password in the URL, asyncpg reads it from PostgreSQL's password file
(`%APPDATA%\postgresql\pgpass.conf` on Windows). The worker reads the same `.env` as the service, and
the same model settings: with the `fake` embedding provider, it embeds with the hashing model. Ctrl+C
stops it.

On Windows, the worker and the database tests run on asyncio's selector event loop, because closing an
asyncpg connection on the default one can fail there with WinError 1236 (`ingestion/loop.py`).

For each job:

1. **Claim.** The oldest queued job, with `FOR UPDATE SKIP LOCKED`, so two workers never take the same
   one. Jobs never started come first, and a job put back in the queue goes after them.
2. **Read.** A child process reads the file and is killed after 120 seconds. Markdown and text must be
   UTF-8. A PDF may have up to 300 pages, which pypdf reads, and its chunks keep their page numbers.
   The text is normalized (NFC, `\n` line breaks, no control characters, at most one blank line in a
   row) and may have up to 1,000,000 characters. The API accepts files of up to 5 MB, so a text file can
   pass the upload and fail here. A scanned PDF has no text: text recognition is not
   done.
3. **Duplicates.** A document whose normalized text is that of another document fails, and its error
   names the other one (R-001-6). A unique index on the text's SHA-256 keeps two jobs that run at once
   from both succeeding (R-006-3).
4. **Chunks** (AD-10). A Markdown file splits at its headings, and each chunk keeps their path, such as
   `Accounts > Passwords`. A PDF splits at its pages. Each part then splits at paragraphs, lines,
   sentences or words: about 1,500 characters a chunk, about 200 of them shared with the chunk before,
   and never more than 1,800.
5. **Embeddings,** 16 chunks a request, with `truncate: false`, so Ollama refuses an input longer than
   the model's context instead of cutting it.
6. **Store.** One transaction replaces the document's chunks, makes the document `Ready` with its
   text's hash, and marks the job `Succeeded`. A reindex job does the same from the stored file.

When something goes wrong:

| What happens | The job |
|---|---|
| The file can't be read, has no text or is too long | `Failed`, with the reason |
| The text is that of another document | `Failed`, with the other document's title |
| The model refuses the text, or its answer can't be used: a `4xx` | `Failed` |
| The model can't be reached: no connection, `429` or `5xx` after the retries, or timeouts | Back in the queue, its attempt given back. The worker waits longer each time, up to 5 minutes |
| The model still can't be reached `TICKETFLOW_AI_JOB_MODEL_WAIT_SECONDS` after the job was queued | `Failed`: reindex once the model is back. So every job ends |
| The worker stops during the job | Claimed again after `TICKETFLOW_AI_JOB_TIMEOUT_SECONDS`, up to `TICKETFLOW_AI_JOB_MAX_ATTEMPTS` claims in all, then `Failed` |
| The document is deleted during the job | Deleted with it. Nothing is stored |
| The database refuses the chunks, or the worker hits a bug | `Failed`, and the worker goes on |
| The database can't be reached | Unchanged. The worker waits longer each time, up to 5 minutes |

A failed job fails its document too, with the same reason, unless the document is `Ready`: then a
failed reindex leaves it `Ready`, with its chunks. A worker that took too long, and whose job another
worker claimed meanwhile, stores nothing: each update checks that the claim is still its own.

With the `ollama` provider, the worker unloads the embedding model once the queue is empty again
(D-010). Its log lines name the job, the document, the attempt, the number of chunks, the model and the
duration. A failure logs a short code, such as `duplicate` or `model`, and the job keeps the sentence.
No line holds the file's text or an exception's message, which could quote it: an unexpected error
logs its type and its last three frames.

## Security

- **Service key.** Every path under `/v1` needs `Authorization: Bearer <service key>`. The check runs
  before routing, so unknown paths and routes added later answer `401` too. WebSocket connections are
  checked as well. Uvicorn is installed without a WebSocket library, so it serves an upgrade request as
  plain HTTP, and `/v1` answers `401` without the key. With a WebSocket library, a connection without
  the key is closed with code 1008 before it is accepted, as the tests show. The key is compared in
  constant time: both sides are SHA-256 digests compared with `hmac.compare_digest`.
- **Run tokens.** A run uses its token only for the TicketFlow API, as `Authorization: Bearer`, and never
  sends it to the model or returns it. The API client ignores proxy settings from the environment and
  follows no redirect, so the token goes to the configured API only.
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
  hides the service key, the paid providers' keys, the credentials of the request being handled (`Authorization` and
  `X-Run-Token`) and anything shaped like a bearer token.
- **Health checks** are logged at `DEBUG` level, because they are frequent and say little.

## Checks

The same checks run in the CI job `ai-service`, except the database tests below:

```powershell
uv sync --locked
uv run --locked ruff check
uv run --locked ruff format --check
uv run --locked mypy
uv run --locked pytest
```

The tests use FastAPI's test client, through `httpx2`, and call no real external service. The model
layer's tests use the fake provider, and an `httpx2.MockTransport` that plays Ollama, Anthropic and OpenAI,
these two under their real SDKs. They need no key. One test
sends requests that carry known key, token, query and body values, makes the application log some of
them by mistake and fail with the key in its error, and then checks that none of those values appears in
the logs.

**Database tests.** The tests marked `integration` run the worker against PostgreSQL: the test
database that the TicketFlow API's tests migrate, as its owner and as the AI test role. Without these
two variables they are skipped. The passwords come from the password file:

```powershell
$env:TICKETFLOW_TEST_DATABASE_URL = "postgresql://ticketflow_test@localhost:5432/ticketflow_test"
$env:TICKETFLOW_TEST_AI_DATABASE_URL = "postgresql://ticketflow_ai_test@localhost:5432/ticketflow_test"
uv run --locked pytest -m integration
```

After a new migration, run `dotnet test` first, which applies it. Each test creates its own documents,
titled `pytest: ...`, and deletes them. CI's `backend` job runs these tests after the .NET tests, with
`TICKETFLOW_TEST_DATABASE_REQUIRED=1`, which makes them fail instead of being skipped.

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
  services.py         What the routes share: the chat model and the open clients
  runs.py             The run contract and the trace each run keeps (AD-11)
  analyze.py          The analyze run
  triage.py           The triage run: the agent's loop and its limits
  tools.py            The agent's tools
  api_client.py       The TicketFlow API, read with a token (AD-02)
  mcp_server.py       The MCP server, a process of its own (AD-12)
  llm/                The model layer: interfaces, the providers, retries, usage
  ingestion/          The worker: extraction, chunking, the job queue's SQL and the loop
  memory.py           Free physical memory
  smoke/              The smoke command and its tool-calling scenario
  evaluation/         The evaluation command: cases, suites, metrics and report
evaluation/           The evaluation's cases, rules and reports
tests/                pytest, one file per module; fake_ollama.py plays Ollama's API,
                      and fake_paid.py Anthropic's and OpenAI's
```
