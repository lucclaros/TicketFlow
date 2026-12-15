# TicketFlow

A support ticket management application built with ASP.NET Core, PostgreSQL and React.

> **Status:** the MVP works end to end: accounts, tickets, assignment, classification, the status
> workflow, the conversation and timeline of a ticket, a work queue with search, filters and sorting,
> and a dashboard. Container packaging, demo data and screenshots are not done yet.

## Stack

- .NET 10, ASP.NET Core Web API, Identity, EF Core with Npgsql
- PostgreSQL 18
- React 19, TypeScript, Vite, React Router, Tailwind CSS
- xUnit v3 and Vitest

## Project layout

```text
src/TicketFlow.Domain            Entities and business rules (no dependencies)
src/TicketFlow.Api               HTTP API and infrastructure
tests/TicketFlow.UnitTests       Domain rules
tests/TicketFlow.IntegrationTests  API tests against a real PostgreSQL database
web                              React single-page application
scripts                          Database setup
docs                             Notes on design and performance
```

## Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | 10.0.x (selected by `global.json`) |
| Node.js | 26 LTS, with npm |
| PostgreSQL | 18, with `psql` |

PostgreSQL can come from the official installer or the zip binaries. The commands below use PowerShell
and run from the repository root.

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

### 2. Configure connection strings

They are stored with .NET user secrets, outside the repository.

```powershell
dotnet user-secrets set "ConnectionStrings:TicketFlow" "Host=localhost;Database=ticketflow;Username=ticketflow_app;Password=$env:TICKETFLOW_APP_PASSWORD" --project src/TicketFlow.Api
dotnet user-secrets set "ConnectionStrings:TicketFlowTest" "Host=localhost;Database=ticketflow_test;Username=ticketflow_test;Password=$env:TICKETFLOW_TEST_PASSWORD" --project tests/TicketFlow.IntegrationTests
```

The environment variables `ConnectionStrings__TicketFlow` and `ConnectionStrings__TicketFlowTest`
also work and take precedence over user secrets.

### 3. Apply the database migrations

Migrations are applied explicitly; the API never changes the schema when it starts. Run this after
the first setup and after pulling new migrations:

```powershell
dotnet tool restore
dotnet ef database update --project src/TicketFlow.Api
```

This updates the development database. The integration tests migrate the test database themselves.

The title search uses the `pg_trgm` extension, which the migrations create. It ships with PostgreSQL
(the official installer and zip binaries include it) and is trusted, so the database owner can create
it without being a superuser.

### 4. Create privileged accounts

The registration page only creates Requester accounts. Support agents and administrators are created
from an interactive terminal, against the database configured for development:

```powershell
dotnet run --project src/TicketFlow.Api -- users create --email agent@example.com --display-name "Sam Agent" --role SupportAgent
```

`--role` is `SupportAgent` or `Administrator`. The command asks for the password twice without showing
it (10 to 128 characters). It cannot be passed as an argument, and the command refuses to run when
input is redirected.

### 5. Run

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

The Vite development server forwards `/api` requests to the API, so no CORS setup is needed.

## API

| Endpoint | Description |
|---|---|
| `GET /api/health` | `200` when the database answers a query, `503` otherwise |
| `GET /api/auth/antiforgery` | `200` with `{ token, user }`: the token for write requests and the account it belongs to (`user` is `null` when anonymous) |
| `POST /api/auth/register` | Creates a Requester: `201`, `400`, `409`, `429` |
| `POST /api/auth/login` | Starts a session: `200`, `400`, `401`, `429` |
| `POST /api/auth/logout` | Ends the session: `204`, `400`, `401` |
| `GET /api/auth/me` | Current user: `200` or `401` |
| `GET /api/dashboard/summary` | Counts over the visible tickets, see [Dashboard](#dashboard): `200`, `401` |
| `GET /api/categories` | Categories available for new tickets: `200`, `401` |
| `GET /api/tickets` | One page of visible tickets as `{ items, page, pageSize, totalCount }`, see [Finding tickets](#finding-tickets): `200`, `400`, `401` |
| `POST /api/tickets` | Creates a ticket (Requester only): `201`, `400`, `401`, `403` |
| `GET /api/tickets/{id}` | A visible ticket: `200`, `401`, `404` |
| `GET /api/tickets/{id}/history` | What happened to a visible ticket, oldest first: `200`, `401`, `404` |
| `GET /api/tickets/{id}/comments` | The conversation of a visible ticket, oldest first: `200`, `401`, `404` |
| `POST /api/tickets/{id}/comments` | `{ body, version }`: `201` with `{ comment, ticket }`, `400`, `401`, `403`, `404`, `409` |
| `GET /api/agents` | Who tickets can be assigned to (staff only): `200`, `401`, `403` |
| `PUT /api/tickets/{id}/assignee` | `{ assigneeId, version }`; `null` unassigns: `200`, `400`, `401`, `403`, `404`, `409` |
| `PUT /api/tickets/{id}/classification` | `{ categoryId, priority, version }`: same codes |
| `POST /api/tickets/{id}/status` | `{ status, comment?, version }`: same codes |

### Tickets

- A new ticket takes `title` (1 to 150 characters), `description` (1 to 4000), `categoryId` and
  `priority` (`Low`, `Medium`, `High` or `Urgent`). Surrounding whitespace is removed before the
  length is checked. The server sets the requester, the number, the `Open` status and the dates (UTC).
  Numbers are unique but may skip values.
- The ticket and its creation history entry are saved in one transaction.
- Requesters see only their own tickets; support agents and administrators see all of them. A ticket
  you cannot see answers `404`, exactly like one that does not exist.
- `assigneeId` in a ticket is only returned to support staff.
- The initial categories are Hardware, Software, Network, Access and accounts, and Other.

### Finding tickets

All parameters of `GET /api/tickets` are optional.

| Parameter | Values |
|---|---|
| `search` | A ticket number, with or without `#`, or any part of a title, ignoring case. At most 100 characters after trimming. |
| `status` | `Open`, `InProgress`, `WaitingForRequester`, `Resolved`, `Closed` |
| `priority` | `Low`, `Medium`, `High`, `Urgent` |
| `categoryId` | A category id |
| `assignment` | `All` (default), `Mine` (assigned to the signed-in user), `Unassigned` |
| `resolved` | `Last7Days`: resolution date within the last seven days |
| `sort` | `Updated` (default), `Created`, `Priority`, `Number` |
| `direction` | `Desc` (default), `Asc` |
| `page`, `pageSize` | From 1; 20 by default, at most 100 |

- The search and the filters apply together. They only narrow what the user can already see: a
  requester searching for someone else's ticket number gets no results.
- `search` is literal text: `%`, `_` and `\` have no special meaning. A number also matches titles
  that contain it, so `42` finds ticket 42 and "Error 420".
- `Mine` is resolved from the session, never from a value sent by the client. Requesters are never
  assignees, so it is empty for them.
- Tickets that tie in the chosen order are ordered by id, in the same direction, so pages do not
  repeat or skip them. Changes made between two page requests can still move a ticket.
- `totalCount` counts everything that matches, before paging. A page past the end has no items.
- Names are matched ignoring case. Unknown names, numbers instead of names and out of range values
  answer `400`. Unknown parameters are ignored.

The web app keeps the view in the address (`/tickets?status=Open&page=2`), so it can be reloaded,
shared and navigated with Back and Forward. Support staff get the All, Mine and Unassigned views.
When the app notices that a different account has taken over, it drops the previous search, filters
and way back to the queue before showing anything to the new one. Addresses already visited can
remain in the browser history.
Indexes and query plans are described in [docs/query-performance.md](docs/query-performance.md).

### Dashboard

The signed-in user's numbers, over the same tickets their list shows: requesters count their own,
support agents and administrators count all.

| Number | Definition | Its list |
|---|---|---|
| Open | Status `Open` | `?status=Open` |
| Unassigned | Status `Open` and no assignee | `?status=Open&assignment=Unassigned` |
| In progress | Status `InProgress` (not waiting for the requester) | `?status=InProgress` |
| Resolved in the last 7 days | Resolution date from seven days ago until now, both included | `?resolved=Last7Days` |

- The seven days are a moving window of 168 hours in UTC, taken from the server's clock.
- A ticket closed after being resolved keeps its resolution date and counts. A reopened ticket loses
  it, and a ticket closed directly from `Open` never had one; neither counts.
- A chart shows the `Open` tickets by priority, so its values add up to the Open number.
- Each card links to its list, which is filtered by the same code that counted it. The two are
  separate requests, so a number can differ from its list if tickets change, or leave the window,
  in between.

### Assignment and classification

| Action | Support agent | Administrator |
|---|---|---|
| Take an unassigned ticket | Yes | Yes |
| Assign an unassigned ticket to someone else | No | Yes |
| Reassign | Own tickets | Any |
| Unassign (only while `Open`) | Own tickets | Any |
| Change category or priority | Own or unassigned | Any |

Requesters can do none of these. Tickets can only be assigned to support agents and administrators.
`Resolved` and `Closed` tickets cannot be reassigned; `Closed` tickets cannot be classified either.

### Status workflow

| From → to | Who | Needs |
|---|---|---|
| `Open` → `InProgress` | Assigned agent, administrator | An assignee |
| `InProgress` → `WaitingForRequester` | Assigned agent, administrator | |
| `WaitingForRequester` → `InProgress` | Assigned agent, administrator | |
| `InProgress` or `WaitingForRequester` → `Resolved` | Assigned agent, administrator | Resolution comment |
| `Resolved` → `InProgress` (reopen) | Its requester, assigned agent, administrator | Reason |
| `Resolved` → `Closed` | Its requester, assigned agent, administrator | |
| `Open` → `Closed` | Administrator | Reason |

`Closed` is final. When a ticket is reopened and its assignee no longer has a support role, it goes
to `Open` and unassigned instead. A comment sent with a change that does not take one is refused.
Comments and reasons are saved in the same transaction as the change, and join the conversation.

### Conversation and timeline

- Everyone who can see a ticket can read its conversation. Its requester, its assigned agent and
  administrators can write in it; `actions.comment` in the ticket says whether you can.
- `body` is 1 to 4000 characters after removing surrounding whitespace. The server sets the author
  and the date.
- A `Closed` ticket keeps its conversation and takes no new comments.
- When the requester comments on their ticket while it is `WaitingForRequester`, it returns to
  `InProgress`. The comment and the status change are saved in one transaction, or neither is.
- A comment on a `Resolved` ticket does not reopen it.
- The web app merges the history and the conversation into one timeline, in order of time. A comment
  written with a status change is shown once, with that change.

### Concurrent changes

`GET /api/tickets/{id}` returns a `version` and the `actions` available to the signed-in user. Every
change and every comment sends that version back, and every accepted one produces a new version, so a
comment cannot slip into a ticket that was closed or changed in the meantime. A `409` with code
`version_conflict` means someone else changed the ticket in between; `invalid_state` and
`assignee_required` mean the current status does not allow the request. A `403` with code
`action_not_allowed` refers to that ticket, not to the session. The web app reloads the ticket and its
conversation, keeps the text being written and waits for the user to send it again. If that reload
fails, it asks for a successful one first.

### Sessions and security

- Sessions use an HttpOnly, SameSite=Lax cookie that expires after 8 hours of inactivity. Outside
  Development and Testing, cookies require HTTPS and use the `__Host-` prefix.
- Every `POST`, `PUT`, `PATCH` and `DELETE` needs the `X-XSRF-TOKEN` header. Request a new token after
  signing in or out.
- The web app reads the account and the token from the same response, so a write is rejected if another
  tab changed the account in the meantime. Rejected writes are never resent automatically. The screen
  notices the change on the next request or reload, not on its own.
- Reads are authorized by the cookie alone, so authenticated responses carry `X-TicketFlow-Account`.
  The web app discards a response produced for another account than the one on screen, along with
  that account's pages and drafts.
- Five failed sign-ins lock an account for 15 minutes. Sign-in and registration are limited to 10
  requests per minute per client address.

Known limitations: email addresses are not confirmed and there is no password reset; registration
reveals whether an email is taken; signing out removes the cookie from the browser but does not revoke
a copy of it. A deployment behind a reverse proxy will also need forwarded headers for the rate limit,
and persisted data protection keys.

In the Development environment only:

- Interactive documentation: <http://localhost:5080/scalar/v1>
- OpenAPI document: <http://localhost:5080/openapi/v1.json>

## Checks

These are the same checks the CI workflow runs.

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

Integration tests need PostgreSQL to be running. They refuse to use a database whose name does not
end with `_test`.
