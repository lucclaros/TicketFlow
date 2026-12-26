# TicketFlow

A support ticket management application built with ASP.NET Core, PostgreSQL and React. Requesters open
tickets, support agents work them through a status workflow, and everyone follows the conversation and
timeline of each ticket.

![Dashboard](docs/screenshots/dashboard-light.png)

| Work queue (dark) | Ticket (light) | Phone (dark) |
|---|---|---|
| ![Queue in the dark theme](docs/screenshots/queue-dark.png) | ![Ticket with its timeline](docs/screenshots/ticket-light.png) | ![Queue on a phone](docs/screenshots/queue-mobile-dark.png) |

The pictures come from the [demo data](#demo-data) and are taken by `npm run screenshots` in `e2e`.
The dashboard and ticket also exist in the other theme (`docs/screenshots`).

## What it does

- Accounts: public registration creates Requesters only; support agents and administrators are created
  from a local command.
- Tickets with category, priority, assignment, a status workflow and a full timeline.
- A work queue with search, filters, sorting and paging, kept in the address.
- A dashboard with the numbers that matter to the signed-in user.
- Optimistic concurrency: two people changing the same ticket never overwrite each other.
- TicketFlow AI, in development: [AI runs](#ai-runs), in which a separate AI service analyzes a ticket
  for support staff, reading it with their own access, proposes actions that a person approves or
  rejects, or answers a question from the knowledge base with its sources. Support staff can turn a resolved
  ticket into an article of it, without the personal data that the application finds. With an access token of
  their own, they can also read TicketFlow from an MCP client
  ([how to connect one](ai-service/README.md#mcp-server)).

Rules and endpoints are described in the [API guide](docs/api.md).

## Stack

- .NET 10, ASP.NET Core Web API, Identity, EF Core with Npgsql
- PostgreSQL 18, with pgvector for TicketFlow AI
- React 19, TypeScript, Vite, React Router, Tailwind CSS
- xUnit v3, Vitest and Playwright

## Architecture

```mermaid
flowchart LR
    Browser["Browser<br/>React single-page app"]
    subgraph Host["ASP.NET Core host (src/TicketFlow.Api)"]
        direction TB
        Pipeline["Pipeline<br/>rate limit, cookie session,<br/>antiforgery, account header"]
        Controllers["Controllers<br/>auth, tickets, dashboard, agents, categories"]
        Cli["Commands<br/>users create, database migrate,<br/>demo seed, tickets embed"]
        Data["EF Core + Identity<br/>AppDbContext"]
    end
    Domain["TicketFlow.Domain<br/>entities and rules,<br/>no dependencies"]
    Db[("PostgreSQL 18")]

    Browser -- "/api (same origin)" --> Pipeline --> Controllers --> Data --> Db
    Cli --> Data
    Controllers --> Domain
    Data --> Domain
```

- In development Vite serves the web app on port 5173 and forwards `/api` to the API on 5080, so the
  browser only talks to one origin and no CORS is needed. In the container image the API serves the
  built web app itself.
- Every business rule (who can do what, which transitions exist) lives in `TicketFlow.Domain` and is
  unit tested without a database. Controllers translate HTTP to those rules and save the result.
- The API never changes the schema on startup. Migrations are applied by a command you run.

## Database

```mermaid
erDiagram
    AspNetUsers ||--o{ Tickets : "requests"
    AspNetUsers |o--o{ Tickets : "is assigned"
    Categories ||--o{ Tickets : "classifies"
    Tickets ||--o{ TicketComments : "has"
    Tickets ||--o{ TicketHistory : "records"
    AspNetUsers ||--o{ TicketComments : "writes"
    AspNetUsers ||--o{ TicketHistory : "causes"
    TicketComments |o--o{ TicketHistory : "explains a change"
    AspNetUsers }o--o{ AspNetRoles : "AspNetUserRoles"

    AspNetUsers {
        uuid Id PK
        string Email UK
        string DisplayName
        string PasswordHash
    }
    AspNetRoles {
        uuid Id PK
        string Name "Administrator, SupportAgent, Requester"
    }
    Categories {
        int Id PK
        string Name UK "case-insensitive"
        bool IsActive
    }
    Tickets {
        uuid Id PK
        int Number UK "shown as #Number"
        string Title
        string Description
        smallint Status "1 Open to 5 Closed"
        smallint Priority "1 Low to 4 Urgent"
        int CategoryId FK
        uuid RequesterId FK
        uuid AssigneeId FK "null while unassigned"
        timestamptz CreatedAt
        timestamptz UpdatedAt
        timestamptz ResolvedAt
    }
    TicketComments {
        uuid Id PK
        uuid TicketId FK
        uuid AuthorId FK
        string Body
        timestamptz CreatedAt
    }
    TicketHistory {
        uuid Id PK
        uuid TicketId FK
        uuid ActorId FK
        smallint EventType "created, status, assignee, category, priority"
        string OldValue
        string NewValue
        uuid CommentId FK "optional"
        timestamptz OccurredAt
    }
```

- Foreign keys are `ON DELETE RESTRICT`: nothing that has history can be deleted by accident.
- The database repeats the important rules as check constraints (status and priority ranges, an
  assignee while work is in progress, a resolution date while resolved), so they hold even if a bug
  skips the domain code.
- `xmin`, PostgreSQL's row version, is the `version` of a ticket, which is how concurrent edits are
  detected. The other Identity tables (claims, logins, tokens) are omitted from the diagram.
- Indexes and query plans: [docs/query-performance.md](docs/query-performance.md).
- TicketFlow AI, in development, adds an `ai` schema: the knowledge base's documents, their files, their
  chunks with embeddings and the ingestion jobs, and an embedding per ticket. A document's file, chunks
  and jobs, and a ticket's embedding, are deleted with the document or the ticket. The AI service reaches
  the schema through a role that has only the privileges it needs, and nothing in `public` (AD-03 in
  [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)).

## Project layout

```text
src/TicketFlow.Domain              Entities and business rules (no dependencies)
src/TicketFlow.Api                 HTTP API, infrastructure and command line
tests/TicketFlow.UnitTests         Domain rules
tests/TicketFlow.IntegrationTests  API tests against a real PostgreSQL database
web                                React single-page application
ai-service                         Python AI service (FastAPI), in development: see its README
e2e                                Playwright journeys against the real API and database
scripts                            Database setup
docs                               API guide, performance notes, screenshots
Dockerfile, compose.yaml           Container packaging
```

## Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | 10.0.x (selected by `global.json`) |
| Node.js | 26 LTS, with npm |
| PostgreSQL | 18, with `psql` and the [pgvector](#pgvector) 1.0 extension |
| Google Chrome | Only for the end-to-end tests (or let Playwright download Chromium) |
| Python and uv | 3.12 and 0.14, only for the AI service ([`ai-service/README.md`](ai-service/README.md)) |
| Ollama | 0.40, optional: only to run the AI service with real local models |

The local path described below was verified on Windows 11 with PowerShell, the .NET SDK installer,
Node.js from nodejs.org and the PostgreSQL 18 zip binaries. The official PostgreSQL installer works too.
All commands run from the repository root.

## Start PostgreSQL

The paths below are examples: point them to your own installation. Adding the `bin` folder to `PATH`
makes `psql`, `pg_isready` and `pg_ctl` available in the current terminal only.

```powershell
# Installer default: C:\Program Files\PostgreSQL\18\bin
# Zip binaries, for example: C:\Tools\PostgreSQL18\pgsql\bin
$pgBin = 'C:\Tools\PostgreSQL18\pgsql\bin'
$env:Path = "$pgBin;$env:Path"

pg_isready -h localhost -p 5432
```

`accepting connections` means PostgreSQL is ready and you can continue with [Setup](#setup).
`no response` means nothing is answering on that port: start it as described below.
`rejecting connections` means it is still starting: wait a few seconds and run it again.

### Installed as a Windows service

The official installer registers a service, usually named `postgresql-x64-18`. Starting it requires a
terminal opened as administrator.

```powershell
Get-Service postgresql*
Start-Service postgresql-x64-18
pg_isready -h localhost -p 5432
```

### Zip binaries (portable)

The server does not start by itself after a reboot. Start it again **with the same data directory**,
which holds your databases, roles and passwords. Do not run `initdb` again: it is only for creating a
new, empty cluster.

```powershell
$pgData = 'C:\Tools\PostgreSQL18\data'   # the directory that contains PG_VERSION

Test-Path "$pgData\PG_VERSION"           # must print True
pg_ctl -D $pgData status
pg_ctl -D $pgData -l "$pgData\..\server.log" -w start    # skip if status says it is running
pg_isready -h localhost -p 5432
```

To stop it, run `pg_ctl -D $pgData stop`. If it fails to start, read `server.log`.
If you do not have a cluster yet, create one first as described in the
[`initdb` documentation](https://www.postgresql.org/docs/18/app-initdb.html).

If Windows shut down while the server was running, `server.log` shows `database system was not properly
shut down; automatic recovery in progress` on the next start. That is expected: PostgreSQL replays its
write-ahead log and is ready a few seconds later, with the data intact. Stopping it with `pg_ctl stop`
before shutting down avoids the recovery.

## pgvector

The `ai` schema keeps embeddings in `vector` columns, so the server needs the
[pgvector](https://github.com/pgvector/pgvector) extension, version 1.0. The PostgreSQL zip binaries for
Windows do not include it. `scripts/setup-ai.sql` checks that it is installed, and stops with a message
when it is not.

- **Containers and CI** use the `pgvector/pgvector:1.0.0-pg18` image, which includes it.
- **Windows, the official route:** pgvector's instructions build it with the C++ tools of Visual Studio.
  Open an `x64 Native Tools Command Prompt for VS`, as administrator if PostgreSQL is under
  `Program Files`, and point `PGROOT` to your installation:

  ```cmd
  set "PGROOT=C:\Program Files\PostgreSQL\18"
  cd %TEMP%
  git clone --branch v1.0.0 https://github.com/pgvector/pgvector.git
  cd pgvector
  nmake /F Makefile.win
  nmake /F Makefile.win install
  ```

- **Windows without Visual Studio:** the development machine builds it with MinGW-w64. That build needs a
  few flags and one header overlay to match the server, which is built with MSVC. The steps, and the
  tests that check them, are in
  [SUPERVISOR_STATUS.md](docs/coordination/SUPERVISOR_STATUS.md#pgvector-build-t-002-rebuilt-on-the-laptop-in-t-008).
  Rebuild it after any replacement of the PostgreSQL binaries, even a minor version.

To check it, run `SELECT default_version FROM pg_available_extensions WHERE name = 'vector';` in any
database: it prints `1.0.0`.

## Setup

### 1. Create the databases

Choose two local passwords (avoid `;` and quotes, which need escaping in connection strings).
The script creates a `ticketflow` database for development and a `ticketflow_test` database for tests,
each owned by its own unprivileged role that cannot connect to the other. It runs once; `psql` asks for
the `postgres` superuser password.

```powershell
$env:TICKETFLOW_APP_PASSWORD = '<app password>'
$env:TICKETFLOW_TEST_PASSWORD = '<test password>'
psql -h localhost -U postgres -d postgres -f scripts/setup-database.sql
```

### 2. Set up the AI part

`scripts/setup-ai.sql` prepares the databases for TicketFlow AI. It needs [pgvector](#pgvector) and a
superuser, because only a superuser can create pgvector's extension. It creates:

- the `vector` extension, in each TicketFlow database that exists;
- `ticketflow_ai_access`, a group role that cannot log in, to which the migrations grant the AI
  service's privileges;
- the AI service's login roles, each of which can connect to its own database only: `ticketflow_ai` for
  `ticketflow`, `ticketflow_ai_test` for `ticketflow_test`, which the integration tests use, and
  `ticketflow_ai_e2e` for the [end-to-end](#end-to-end-journey) database.

Choose a password for each role, as in step 1:

```powershell
$env:TICKETFLOW_AI_DB_PASSWORD = '<AI development password>'
$env:TICKETFLOW_AI_TEST_DB_PASSWORD = '<AI test password>'
psql -h localhost -U postgres -d postgres -f scripts/setup-ai.sql
```

- A role whose variable is not set or is empty is skipped, with a message. Set the E2E role's
  `TICKETFLOW_AI_E2E_DB_PASSWORD` when you create the E2E database.
- Running it again changes nothing, except that it stores the passwords it is given again. It never
  drops or recreates a database, so it is also how an existing installation is upgraded (see below).
- `-v test_database=<name>` gives the test role another test database instead, whose name must end
  with `_test`.

The migrations stop with a message that names the script when the extension or the group role is
missing.

### 3. Configure connection strings

They are stored with .NET user secrets, outside the repository.

```powershell
dotnet user-secrets set "ConnectionStrings:TicketFlow" "Host=localhost;Database=ticketflow;Username=ticketflow_app;Password=$env:TICKETFLOW_APP_PASSWORD" --project src/TicketFlow.Api
dotnet user-secrets set "ConnectionStrings:TicketFlowTest" "Host=localhost;Database=ticketflow_test;Username=ticketflow_test;Password=$env:TICKETFLOW_TEST_PASSWORD" --project tests/TicketFlow.IntegrationTests
dotnet user-secrets set "ConnectionStrings:TicketFlowAiTest" "Host=localhost;Database=ticketflow_test;Username=ticketflow_ai_test;Password=$env:TICKETFLOW_AI_TEST_DB_PASSWORD" --project tests/TicketFlow.IntegrationTests
```

The environment variables `ConnectionStrings__TicketFlow`, `ConnectionStrings__TicketFlowTest` and
`ConnectionStrings__TicketFlowAiTest` also work and take precedence over user secrets. The tests connect
as `ticketflow_ai_test` to check that the AI role can do what it needs, and nothing else.

### 4. Apply the database migrations

Migrations are applied explicitly; the API never changes the schema when it starts. Run this after
the first setup and after pulling new migrations:

```powershell
dotnet tool restore
dotnet run --project src/TicketFlow.Api -- database migrate
```

This updates the development database. The integration tests migrate the test database themselves.
`dotnet ef database update --project src/TicketFlow.Api` does the same thing.

The title search uses the `pg_trgm` extension, which the migrations create. It ships with PostgreSQL
(the official installer and zip binaries include it) and is trusted, so the database owner can create
it without being a superuser. pgvector's `vector` extension is not trusted, so step 2 creates it, and
the migrations only check that it is there.

### 5. Create privileged accounts

The registration page only creates Requester accounts. Support agents and administrators are created
from an interactive terminal, against the database configured for development:

```powershell
dotnet run --project src/TicketFlow.Api -- users create --email agent@example.com --display-name "Sam Agent" --role SupportAgent
```

`--role` is `SupportAgent` or `Administrator`. The command asks for the password twice without showing
it (10 to 128 characters). It cannot be passed as an argument, and the command refuses to run when
input is redirected.

### Demo data

To try the application with something in it, load fictitious accounts, tickets and knowledge-base
documents:

```powershell
dotnet run --project src/TicketFlow.Api -- demo seed
```

The command asks for one password, without echo, shared by all the demo accounts. For scripts, set
`TICKETFLOW_DEMO_PASSWORD` instead. The password is never printed, passed as an argument or stored in
the repository.

| Account | Role |
|---|---|
| `morgan.admin@example.com` | Administrator |
| `sam.agent@example.com`, `priya.agent@example.com` | Support agents |
| `alex.rivera@example.com`, `jamie.chen@example.com`, `taylor.brooks@example.com` | Requesters |

- It creates 6 accounts and 24 tickets across all statuses and priorities, with conversations, an
  information request waiting for its requester, and tickets resolved or closed in the last days. The
  dates are relative to the moment you run it, so the dashboard has something to show.
- It adds 9 synthetic knowledge-base documents, 6 for everyone and 3 for staff, labeled as synthetic.
  They stay `Pending` until the ingestion worker runs (`ai-service/README.md`).
- It is idempotent: running it again adds only what is missing and never changes an account, ticket
  or document that exists. A different password is not applied to accounts that already exist.
- It writes to whatever database `ConnectionStrings:TicketFlow` points to, so keep it away from data you
  care about. To try it on a database of its own, create one and set `ConnectionStrings__TicketFlow`
  for that terminal.

### Upgrading an existing installation

An installation from before TicketFlow AI keeps its databases, accounts and tickets. After pulling the
new version:

1. Install [pgvector](#pgvector) on the server.
2. Run `scripts/setup-ai.sql` as in [step 2](#2-set-up-the-ai-part). If you have the E2E database, set
   `TICKETFLOW_AI_E2E_DB_PASSWORD` as well.
3. Add `ConnectionStrings:TicketFlowAiTest` to the test project, as in
   [step 3](#3-configure-connection-strings).
4. Apply the migrations as in [step 4](#4-apply-the-database-migrations). The new ones only add tables
   and the `ai` schema: no existing row changes.

For containers, see [Containers](#containers).

## Run the application

First terminal, the API on <http://localhost:5080>:

```powershell
dotnet run --project src/TicketFlow.Api
```

Second terminal, the web app on <http://localhost:5173>:

```powershell
cd web
npm ci
npm run dev
```

In Development the API also serves its interactive reference at <http://localhost:5080/scalar/v1> and the
OpenAPI document at <http://localhost:5080/openapi/v1.json>.

## AI runs

An AI run is work that the AI service ([`ai-service`](ai-service/README.md)) does on a ticket for a
support agent or an administrator. The first kind, `Analyze`, summarizes the ticket and its
conversation. `Triage` is an agent that proposes actions on the ticket, which a person approves or
rejects. The API queues the run, and a background dispatcher sends it to the AI service with a
token that acts as the person who started it, only for the run's duration. The [API guide](docs/api.md#ai-runs)
describes the endpoints. In the web app, support staff find both on the ticket's page, and every run on the
"AI runs" page.

Without the AI service, the API works as before: starting a run answers `503`, and `/api/health` says
the AI is `NotConfigured`. To connect them:

1. Set up the AI service as [its README](ai-service/README.md#set-up) says. Its default model provider,
   `fake`, needs no model.
2. Give the API the service's address and the key from `ai-service/.env`. These commands copy the key
   into the API's user secrets without displaying it, and without passing it as an argument:

   ```powershell
   $key = ((Get-Content ai-service\.env) -match '^TICKETFLOW_AI_SERVICE_KEY=') -replace '^TICKETFLOW_AI_SERVICE_KEY=', ''
   @{ 'AiService:BaseUrl' = 'http://127.0.0.1:8090'; 'AiService:ServiceKey' = "$key" } |
       ConvertTo-Json | dotnet user-secrets set --project src/TicketFlow.Api
   Remove-Variable key
   ```

3. Start the AI service (`uv run ticketflow-ai` in `ai-service`) and the API. `/api/health` then says the
   AI is `Available`.

| API setting | Default | Meaning |
|---|---|---|
| `AiService:BaseUrl` | none | The AI service's address. Set it together with the key, or neither |
| `AiService:ServiceKey` | none | The service's `TICKETFLOW_AI_SERVICE_KEY`, 32 characters or more |
| `AiRuns:MaxConcurrentRuns` | `1` | Runs sent at a time, 1 to 8. The others wait in the queue |
| `AiRuns:TimeoutSeconds` | `120` | A run's time limit, from the moment it is sent |
| `AiRuns:TokenMarginSeconds` | `30` | A run's token expires this long after the time limit, even if revoking it fails |
| `AiRuns:PollSeconds` | `5` | How often the dispatcher looks for queued runs when nothing wakes it |
| `AiRuns:DispatcherEnabled` | `true` | `false` keeps runs queued in this process, as the tests do |
| `TicketEmbeddings:MinSimilarity` | `0.75` | Less similar tickets are not shown as similar |
| `TicketEmbeddings:PollSeconds` | `10` | How often the API looks for tickets to embed when nothing wakes it |
| `TicketEmbeddings:Enabled` | `true` | `false` leaves the tickets waiting in this process, as the tests do |
| `RateLimiting:AiRunsPerMinute` | `10` | Runs a user may start per minute |
| `RateLimiting:KnowledgeBaseSearchesPerMinute` | `60` | Knowledge-base searches a user may make per minute |

The AI service's own settings, its address for the API (`TICKETFLOW_AI_API_URL`) among them, are in its
README. One API process is assumed: when it starts, it fails the runs that were in progress as
`interrupted`.

### Similar tickets

With the AI service connected, the API also embeds each new ticket in the background, and a ticket's page shows
support staff the similar ones. The tickets from before need one command, and the API embeds them while it runs:

```powershell
dotnet run --project src/TicketFlow.Api -- tickets embed
```

After a change of the embedding model, `tickets embed --all` does every ticket again. Tickets embedded by
different models are never compared, and the page cannot tell that apart from having no similar ticket. The API logs a
warning when it embeds a ticket and others still have another model's embeddings.

### GitHub issues

The agent of a `Triage` run can propose a GitHub issue for a bug in the company's own software. A person reads the
whole text, and only then the API sends it, to the one repository in the configuration. It is off by default.

| API setting | Default | Meaning |
|---|---|---|
| `GitHub:Mode` | `Off` | `Demo` keeps the request that it would send, and sends nothing. `Live` creates real issues |
| `GitHub:Repository` | none | Where the issues go, as `owner/name`. Needed unless the mode is `Off` |
| `GitHub:Token` | none | Needed for `Live`. A secret |
| `GitHub:WebhookSecret` | none | Turns the webhook on, in `Live`. A secret of 32 characters or more |
| `GitHub:ApiUrl` | `https://api.github.com` | Only that, or a fake one on this machine |
| `GitHub:PollSeconds` | `10` | How often the API looks for issues to try again |

To see it without an account, set `GitHub:Mode` to `Demo` and `GitHub:Repository` to any name, such as
`example/demo`. For real issues:

1. Choose the repository. If it is public, anybody can read the issues. The text leaves names, contact details and
   secrets out by patterns, which can miss some, so the person who approves has to read it.
2. On GitHub, create a [fine-grained token](https://github.com/settings/personal-access-tokens) for that repository
   only, with **Issues: Read and write** and no other permission.
3. Store it without displaying it or passing it as an argument:

   ```powershell
   $token = Read-Host 'GitHub token' -AsSecureString
   @{ 'GitHub:Mode' = 'Live'; 'GitHub:Repository' = 'owner/name'
      'GitHub:Token' = [Net.NetworkCredential]::new('', $token).Password } |
       ConvertTo-Json | dotnet user-secrets set --project src/TicketFlow.Api
   Remove-Variable token
   ```

   In production, use the environment variable `GitHub__Token`.
4. Optional: to get an internal note when an issue is closed, make a random secret and store it in the same way as
   `GitHub:WebhookSecret`. In the repository's settings, add a webhook to
   `https://<your host>/api/integrations/github/webhook`, with content type `application/json`, that secret, and only
   the "Issues" event. GitHub has to reach that address, so it does not work with `localhost`.

These steps follow GitHub's documentation. They were not run against the real GitHub: the tests use a fake server.

### Escalation notifications

When a person approves the agent's proposal to escalate a ticket, the API can announce it in a Slack or Discord channel.
It is off by default. The message has the ticket's number, and a link if you set one: no title, name or reason, because
the channel may have readers who cannot see the ticket.

| API setting | Default | Meaning |
|---|---|---|
| `Notifications:Mode` | `Off` | `Demo` keeps the message that it would send, and sends nothing. `Live` sends it |
| `Notifications:Channel` | none | `Slack` or `Discord`. Needed unless the mode is `Off` |
| `Notifications:WebhookUrl` | none | Needed for `Live`. A secret: whoever has it can write to the channel |
| `Notifications:PublicUrl` | none | TicketFlow's address, such as `https://tickets.example.com`, for the link to the ticket |
| `Notifications:PollSeconds` | `10` | How often the API looks for notifications to try again |

For real messages, create an [incoming webhook](https://docs.slack.dev/messaging/sending-messages-using-incoming-webhooks)
in Slack, or a webhook in the settings of a Discord channel. Store its address without displaying it:

```powershell
$url = Read-Host 'Webhook URL' -AsSecureString
@{ 'Notifications:Mode' = 'Live'; 'Notifications:Channel' = 'Slack'
   'Notifications:WebhookUrl' = [Net.NetworkCredential]::new('', $url).Password } |
    ConvertTo-Json | dotnet user-secrets set --project src/TicketFlow.Api
Remove-Variable url
```

In production, use the environment variable `Notifications__WebhookUrl`. The ticket's page says whether the message was
sent. When Slack or Discord does not answer clearly, the API sends it again, so **the channel can get the same message
up to three times**: these webhooks have no way to check. None of this was run against the real Slack or Discord.

## Checks

These are the same checks the CI workflow runs, in its jobs `backend`, `frontend`, `ai-service`, `e2e` and
`containers`.

```powershell
dotnet restore
dotnet format --verify-no-changes --no-restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
dotnet tool restore
dotnet ef database update --project src/TicketFlow.Api --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project src/TicketFlow.Api --configuration Release --no-build
```

```powershell
cd web
npm ci
npm run lint
npm run typecheck
npm test
npm run build
```

```powershell
cd ai-service
uv sync --locked
uv run --locked ruff check
uv run --locked ruff format --check
uv run --locked mypy
uv run --locked pytest
```

Integration tests need PostgreSQL to be running, with both test connection strings. They refuse to use a
database whose name does not end with `_test`. The `backend` job also runs `scripts/setup-ai.sql` twice,
and checks that the second run leaves the roles, their privileges and the extensions as they were. After
the .NET tests, it runs the AI service's database tests (`uv run pytest -m integration`) on the test
database they migrated: [the AI service's README](ai-service/README.md#checks) says how to run them
locally. The `ai-service` job runs the other tests.

### End-to-end journey

Two Playwright tests drive a real browser. In the first, a requester registers and opens a ticket, an agent
takes it, asks for information and resolves it, and the requester answers and signs out. In the second, the
AI answers a question, analyzes a ticket and proposes actions that an agent approves, with simulated models.
They start the API, the web app and the AI service, which needs [uv](ai-service/README.md#requirements),
against a **separate** `ticketflow_e2e` database. Details, including how a failed sign-in is diagnosed, are in [e2e/README.md](e2e/README.md).

```powershell
$env:TICKETFLOW_E2E_DB_PASSWORD = '<e2e database password>'
psql -h localhost -U postgres -d postgres -f scripts/setup-e2e-database.sql   # once
$env:TICKETFLOW_AI_E2E_DB_PASSWORD = '<AI e2e database password>'
psql -h localhost -U postgres -d postgres -f scripts/setup-ai.sql             # after it; safe to rerun

$env:E2E_CONNECTION_STRING = "Host=localhost;Database=ticketflow_e2e;Username=ticketflow_e2e;Password=$env:TICKETFLOW_E2E_DB_PASSWORD"
$env:E2E_AI_DATABASE_URL = 'postgresql://ticketflow_ai_e2e:<AI e2e database password>@localhost:5432/ticketflow_e2e'
$env:E2E_PASSWORD = '<a password for the fictitious accounts>'
$env:E2E_BROWSER_CHANNEL = 'chrome'     # use the installed Chrome; leave unset to use Playwright's Chromium

cd web; npm ci; cd ../e2e
npm ci
npm test
```

## Containers

`Dockerfile` builds one image with the API and the built web app. `compose.yaml` runs it with PostgreSQL 18
and pgvector (the `pgvector/pgvector:1.0.0-pg18` image), and two volumes (database files, and the keys that
protect session cookies). The AI setup, migrations and demo data are separate commands you run on purpose.

```powershell
Copy-Item .env.example .env        # then write POSTGRES_PASSWORD in .env; Git ignores it
docker compose build
docker compose up -d --wait db     # returns once PostgreSQL accepts connections over TCP
docker compose run --rm setup-ai   # the vector extension and the AI group role
docker compose run --rm migrate
docker compose run --rm demo       # optional, see below
docker compose up -d app           # http://localhost:8080
```

- `setup-ai` runs `scripts/setup-ai.sql` as the image's superuser. No AI service runs in Compose yet, so
  the script skips the AI login roles, with a message. Running it again changes nothing.
- **Upgrading** an installation from before TicketFlow AI: keep your `.env`, and run `build`, `up -d --wait
  db`, `setup-ai`, `migrate` and `up -d app`. `up -d --wait db` recreates the database container from the
  pgvector image and keeps the volume, and with it the data. This path was not run: CI always starts from
  an empty volume.
- `POSTGRES_PASSWORD` is required and has no default. `TICKETFLOW_DEMO_PASSWORD` is only for the demo
  command: leave it empty and `docker compose run --rm demo` asks for the password without echo in an
  interactive terminal, and stops with a message when there is none. Skip that step and nothing needs it.
- Start the database before migrating: on a cold start the `db` health check waits for a real TCP
  connection, so `--wait` (or `migrate`, which depends on it) does not go ahead early.
- The port is published on `127.0.0.1` only. Data survives `docker compose down`; add `-v` to delete it.
- Containers run in Production mode, where session cookies require HTTPS. For `http://localhost` the
  compose file sets `Session__AllowInsecureCookies`, which must be removed, and HTTPS put in front, for
  anything other machines can reach.
- **Verified on a Linux runner.** In GitHub Actions, the `containers` job builds the image and runs this
  exact sequence: `docker compose up -d --wait db`, `setup-ai`, `migrate`, the check that `demo` refuses to
  run without a password, `demo`, and `app`, then calls `/api/health`, loads the web app and expects a 404
  for an unknown API path. It passed in the same runs as the `backend`, `frontend` and `e2e` jobs, with
  `setup-ai` and the pgvector image since run 51087773278 (T-014).
- **Not run on the Windows development machine**, where Docker is not installed, so the local path that
  was verified there is the native one described above. What the runner does not cover is typing the demo
  password into the prompt of a container with a terminal.

## API

A summary of the endpoints is in the [API guide](docs/api.md), together with the rules behind them. The
running API describes itself in OpenAPI (see [Run the application](#run-the-application)).

## Security

What is protected, the threat model, and what is missing before an internet deployment are in
[docs/SECURITY.md](docs/SECURITY.md).

## Known limitations

- Email addresses are not confirmed and there is no password reset.
- Registration reveals whether an email is taken.
- Signing out removes the cookie from the browser but does not revoke a copy of it.
- Behind a reverse proxy the rate limit needs forwarded headers to see client addresses.
- The dashboard refreshes when you open it, not by itself. The dashboard and "resolved" queries were not
  measured with a large volume of data ([docs/query-performance.md](docs/query-performance.md)).
- Screen readers and browsers other than Chrome were not tested.
- There is no attachment support, email notification or ticket deletion.
- Docker Compose was verified on a Linux runner only, not on Windows with Docker Desktop (see [Containers](#containers)).

## License

TicketFlow is released under the [MIT License](LICENSE).
