# TicketFlow

A support ticket management application built with ASP.NET Core, PostgreSQL and React.

> **Status:** project foundation. The API exposes a database health check and the web app displays it.
> Authentication and ticketing are not implemented yet.

## Stack

- .NET 10, ASP.NET Core Web API, Npgsql
- PostgreSQL 18
- React 19, TypeScript, Vite
- xUnit v3 and Vitest

## Project layout

```text
src/TicketFlow.Domain            Business rules (no dependencies; empty for now)
src/TicketFlow.Api               HTTP API and infrastructure
tests/TicketFlow.IntegrationTests  API tests against a real PostgreSQL database
web                              React single-page application
scripts                          Database setup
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

### 3. Run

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
