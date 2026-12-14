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

PostgreSQL can come from the official installer or the zip binaries. If `psql` is not on your `PATH`,
call it with its full path. The commands below use PowerShell and run from the repository root.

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
