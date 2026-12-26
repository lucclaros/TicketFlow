# TicketFlow AI architecture

This document describes the architecture that TicketFlow AI is moving to, and the decisions behind it.
The MVP (ticketing, roles, workflow, dashboard) is described in the [README](../README.md) and the
[API guide](api.md); everything here builds on it without replacing it.

Status: **approved** in review R-001 (2026-12-22), with the review's findings folded in (T-005). The
implementation follows the *Decision* sections, and changing one of them takes a new decision, recorded
here. The task breakdown is in [PROJECT_STATUS.md](PROJECT_STATUS.md).

## Starting point

| Part | Today |
|---|---|
| API | ASP.NET Core (.NET 10), controllers, cookie sessions with Identity, antiforgery on every write, rate limit per IP address on sign-in and registration |
| Domain | `TicketFlow.Domain`: ticket rules (workflow, assignment, classification, conversation), no dependencies |
| Data | PostgreSQL 18, EF Core migrations applied by an explicit command, `pg_trgm` for title search |
| Web | React 19 SPA, same origin through the Vite proxy in development and through the API in the container |
| Tests | xUnit unit and integration tests against real PostgreSQL, Vitest, one Playwright journey |
| Delivery | Dockerfile and Compose (API + PostgreSQL), GitHub Actions with backend, frontend, E2E and container jobs |

Two properties of the MVP shape everything below:

- **One definition of visibility.** `TicketVisibility.VisibleTo` decides which tickets a user can see;
  every read starts there. Staff (support agents and administrators) see every ticket, requesters only
  their own.
- **Optimistic concurrency.** Every ticket has a `version` (PostgreSQL `xmin`). Every change sends it back
  and a stale one answers `409 version_conflict`.

## Target architecture

```mermaid
flowchart TB
    subgraph Clients
        Browser["Browser<br/>React SPA"]
        McpClient["MCP client<br/>(Claude Desktop, Inspector)"]
    end

    subgraph Core["TicketFlow API (.NET) — system of record"]
        direction TB
        Auth["Authentication<br/>cookie session · bearer tokens"]
        TicketsApi["Tickets, comments,<br/>internal notes"]
        AiApi["AI runs, proposals,<br/>knowledge base"]
        Dispatcher["Run dispatcher<br/>(background service)"]
        Integrations["Integrations<br/>GitHub Issues, webhooks"]
    end

    subgraph AiService["AI service (Python, FastAPI)"]
        direction TB
        Llm["LLM layer<br/>fake · Ollama · paid adapters"]
        Rag["Retrieval and<br/>grounded answers"]
        Agent["Agent loop<br/>tools · limits"]
        Worker["Ingestion worker<br/>extract · chunk · embed"]
    end

    Mcp["MCP server (Python)"]
    Db[("PostgreSQL 18 + pgvector<br/>public: tickets, identity<br/>ai: documents, chunks, embeddings")]
    Ollama["Ollama (local)"]
    GitHub["GitHub API"]

    Browser -- "cookie + antiforgery" --> Auth
    McpClient -- stdio --> Mcp
    Mcp -- "personal access token" --> Auth
    Auth --> TicketsApi & AiApi
    AiApi --> Dispatcher
    Dispatcher -- "service key" --> Agent
    AiApi -- "service key" --> Rag
    Agent -- "delegated run token" --> Auth
    Agent --> Rag --> Llm
    Llm --> Ollama
    Core -- "EF Core (owner)" --> Db
    AiService -- "least-privilege role,<br/>ai schema only" --> Db
    Integrations -- "token" --> GitHub
    GitHub -- "signed webhook" --> Integrations
```

The .NET API stays the only authority on who can see and change what. The AI service is a specialist that
reasons over data the API hands it or lets it read, and every tool it uses is an API call made with the
identity of the person who started the run. The application keeps working when the AI service or Ollama is
down: AI features report that they are unavailable, and ticketing is unaffected.

### The end-to-end flow

This is the flow that the first milestone (M1) makes work, from a new ticket to an approved and audited
action.

```mermaid
sequenceDiagram
    autonumber
    actor Agent as Support agent
    participant Web as React app
    participant Api as .NET API
    participant Ai as AI service
    participant Llm as LLM (Ollama or fake)
    participant Db as PostgreSQL

    Agent->>Web: Open a ticket, choose Triage with AI
    Web->>Api: POST /api/tickets/{id}/ai/runs (cookie, antiforgery)
    Api->>Api: Staff only, rate limit, visibility
    Api->>Db: AiRun (queued)
    Api-->>Web: 202 runId
    Note over Api,Db: Later, the dispatcher takes the run
    Api->>Db: Delegated token (hashed, expires after the run timeout)
    Api->>Ai: POST /v1/runs (service key, token header, allowed tools, limits)
    loop At most N steps
        Ai->>Llm: Messages and tool schemas, without secrets
        Llm-->>Ai: Tool call or final answer
        Ai->>Api: Tool call as the agent (bearer delegated token)
        Api->>Db: Same queries and VisibleTo rule as the UI
        Api-->>Ai: Result (only what this user may see)
    end
    Ai-->>Api: Result: answer, citations, proposals, usage, trace
    Api->>Db: Keep proposals for this ticket only, store the run, revoke the token
    Web->>Api: Poll the run, show sources and proposals
    Agent->>Web: Approve proposal
    Web->>Api: POST /api/ai/proposals/{p}/approve (cookie, antiforgery)
    Api->>Db: Domain operation as the approver, version check, used once, run as origin in history
    Api-->>Web: Ticket after the change
```

Steps 3–4, 6, 11–12, 14 and 18 are deterministic code: permission checks, queries, validation, recording
and execution. Only step 9 is the model's: which tool to call next, what to propose and what to write.
None of its decisions changes data by itself; the only change, in step 18, is made by the API for the
person who approved it.

### New data

```mermaid
erDiagram
    Tickets ||--o{ TicketInternalNotes : "has (staff only)"
    Tickets ||--o| TicketEmbeddings : "is embedded as"
    Tickets ||--o| TicketEmbeddingJobs : "waits for"
    Tickets |o--o{ AiRuns : "analyzed by"
    Tickets ||--o{ ActionProposals : "targets"
    Tickets ||--o{ TicketHistory : "has"
    AiRuns |o--o{ TicketHistory : "originates"
    AiRuns ||--o{ AiRunSteps : "trace"
    AiRuns ||--o{ LlmCalls : "usage"
    AiRuns ||--o{ ActionProposals : "proposes"
    AiRuns ||--o{ AccessTokens : "delegated token"
    KbDocuments ||--o| KbDocumentFiles : "original file"
    KbDocuments ||--o{ KbChunks : "split into"
    KbDocuments |o--o| Tickets : "published from"
    IngestionJobs }o--|| KbDocuments : "processes"

    AiRuns {
        uuid Id PK
        uuid TicketId FK "null for answer runs"
        uuid RequestedById FK "the staff member it acts as"
        int Kind "1 Analyze, 2 Answer; triage later"
        string Question "answer runs only"
        int Status "1 Queued, 2 Running, 3 Succeeded, 4 Failed"
        timestamptz StartedAt "when the dispatcher sent it"
        timestamptz FinishedAt
        string ErrorCode "with Error, its fixed sentence"
        jsonb Result
        uint TicketVersion "T-022, advanced by compare-and-set"
    }
    AiRunSteps {
        uuid RunId FK
        int Ordinal
        int Kind "1 Deterministic, 2 Model"
        string Name
        string Summary
        float DurationMs
    }
    LlmCalls {
        uuid RunId FK
        int Ordinal
        string Model "with its provider and the call's purpose"
        int InputTokens
        int OutputTokens
        float LatencyMs
        int Attempts
        numeric Cost "US dollars"
        string ErrorCode "nullable: a call that failed"
    }
    TicketHistory {
        uuid RunId FK "new and nullable, never shown to requesters"
    }
    KbDocuments {
        uuid Id PK
        string Title
        string Audience "Staff or Everyone"
        bytea FileHash UK "SHA-256 of the uploaded bytes"
        bytea NormalizedHash UK "SHA-256 of the normalized text, set by the worker"
        string Status "Pending, Ready, Failed"
        string Error "why ingestion failed"
        uuid SourceTicketId FK "unique; only with the Staff audience"
    }
    KbChunks {
        uuid Id PK
        uuid DocumentId FK
        int Ordinal
        string Text
        string Heading "and page, for citations"
        vector Embedding "vector(768)"
        string Model "embedding model that produced it"
    }
    ActionProposals {
        uuid Id PK
        uuid TicketId FK
        uint TicketVersion "version that was read"
        string Kind "classify, assign, status, note, escalate, github_issue"
        json Payload
        string Status "Pending, Executed, Rejected, Stale, Expired"
    }
    AccessTokens {
        uuid Id PK
        uuid UserId FK
        uuid RunId FK "delegated tokens only"
        int Kind "1 Delegated, 2 Personal"
        string Name "personal tokens only"
        bytea Hash "SHA-256, the token itself is never stored"
        string[] Scopes "read-only scopes"
        timestamptz CreatedAt
        timestamptz ExpiresAt
        timestamptz RevokedAt
    }
```

`KbDocuments`, `KbDocumentFiles`, `KbChunks`, `IngestionJobs`, `TicketEmbeddings` and `TicketEmbeddingJobs`
are in the `ai` schema (AD-03). The other new tables are in `public`, next to the existing ones, and only the API uses them.

## Decisions

### AD-01 — Keep .NET as the system of record; add Python for AI only

**Decision.** The ASP.NET Core API keeps owning users, tickets, permissions and every state change. A new
Python service (FastAPI, Pydantic) holds the AI-specific work: LLM calls, embeddings, ingestion,
retrieval, the agent loop, the MCP server and the evaluation harness.

**Why.** The ticketing core works, is tested and is published; rewriting it would add risk and no value.
Python is where the AI tooling is (provider SDKs, the MCP SDK, PDF extraction, scikit-learn, evaluation),
and a portfolio for AI roles should show it. The split follows a real boundary: deterministic business
rules on one side, probabilistic model work on the other.

**Consequences.** Two services to run and test. To keep that manageable, the AI service is optional at run
time (graceful degradation), stateless apart from the knowledge-base tables, and reachable only from the
API (it is not published in Compose).

### AD-02 — Authorization stays in the backend; the AI acts as the user who started it

**Decision.**

- **Browser → API:** unchanged (cookie session, antiforgery, roles).
- **API → AI service:** a service key in the `Authorization` header, compared in constant time, from
  configuration (user secrets, `.env`). The AI service accepts nothing else. It listens on `127.0.0.1` by
  default, and in Compose it is reachable only on the internal network.
- **AI service → API (tools):** every tool is an HTTP call to the API with a **delegated run token**: a
  random 256-bit bearer token, stored only as a SHA-256 hash, bound to the run and the user, with
  read-only scopes (tickets, knowledge base).
  - **Lifetime.** The dispatcher creates it when it sends the run, not when the run is queued, so time in
    the queue does not use it up. It expires after the run timeout plus a short margin, and the dispatcher
    enforces the run timeout.
  - **Revocation.** It is revoked when the run ends. At startup, the API marks the runs left `Running` as
    failed and revokes their tokens.
  - **Current role.** On every call the API reloads the user and their *current* role, so a demoted
    user's run loses access immediately.
- **MCP client → API:** a **personal access token** that a user creates in the app (same table, kind
  `Personal`, read-only scopes, expiry, revocable). In v1 only staff can create one, as with every AI
  feature (AD-04). The MCP server is just another API client. As built (T-031):
  - **Lifetime.** Chosen by the user, 90 days at most, enforced by the service. There is no token without an end.
  - **Revocation.** Only its owner revokes a token, one or all at once. **An administrator cannot revoke someone
    else's in v1,** and the application cannot change a role either. A token does follow its user's current role: in
    the database, taking the staff role away stops every token at once, but does not revoke it, so it would work
    again with the role. Whoever adds account management adds the revocation.
  - **A password change must revoke the user's personal tokens** (R-004-2), because people change a password when
    somebody else may have their access. The application has no password change or reset yet. Whoever adds one adds
    this, with a test. Until then, "Revoke all" is the way.
  - **Management is cookie-only,** so a stolen token cannot create another one that outlives it.
- **Tools reuse the UI's endpoints** (`GET /api/tickets`, `/api/tickets/{id}`, `/history`, `/comments`)
  where they exist, so they run the same queries and the same `VisibleTo` rule as the list and detail
  views. New read endpoints (similar tickets, knowledge-base search) start from `VisibleTo` too.
- **Tokens are read-only and opt-in per endpoint.** A request without an `Authorization` header uses the
  cookie, as before. Only the `GET` endpoints that tools need accept bearer tokens: each one opts in with
  `[AccessTokenScope]`, which names the scope it needs. One rule, a middleware between authentication
  and authorization, refuses tokens everywhere else, checks the scope, and requires a staff role (T-012).
  It is central rather than a policy on each endpoint, so an endpoint added later is closed to tokens
  without anything to remember. Every endpoint that changes data stays cookie-only (a human session with
  antiforgery), so a token can never change anything, and antiforgery needs no exemption for tokens.
  What the agent wants to change travels as proposals in the run's result (AD-07).
- **One identity per request.** If an endpoint authenticated both schemes, ASP.NET Core would merge both
  principals into one with two identities, and a request carrying a requester's cookie and a staff
  member's token could pass a role check through either of them. So a policy scheme picks exactly one
  handler: the bearer handler when the request has an `Authorization` header, the cookie otherwise. A
  request that carries both is evaluated as the token's user only, and a test sends both credentials.
- **Secrets stay out of run data.** The service key and the tokens never appear in prompts, traces,
  `LlmCalls`, error messages or logs.
  - The delegated token travels in its own header of `POST /v1/runs`, `X-Run-Token`, not in the run's
    payload, and only the tool layer holds it, outside the model's context.
  - Request logging never records headers, query strings or bodies. In the AI service, a redacting log
    formatter also hides the service key and the request's credentials if some code logs them by mistake
    (T-010).
  - A test runs a run with known secret values and searches for them in the stored run, its steps and its
    LLM calls, in the messages the fake model received, and in the captured logs of both services.

**How the model never receives data its user could not see.** The model only sees (1) what the API returns
to tool calls made with the user's token, which passes through the same visibility rules as the UI, and
(2) knowledge-base chunks filtered by an audience list that the API computes from the user's role and
passes to the AI service; the model cannot choose or widen that filter, because it is not a tool
parameter. Tool results are also trimmed to what the task needs: no email address reaches the model, and
results about other tickets carry no people's names (AD-11).

**Why not let the AI service query tickets directly?** It would need its own copy of the permission rules,
and the two copies would drift. One authority is simpler and safer.

### AD-03 — EF Core owns the whole schema; the AI service gets a least-privilege role

**Decision.**

- **One owner of the schema.** EF Core migrations, run by the existing `database migrate` command, own
  every table, including the new `ai` schema and its `vector(768)` columns (through
  `Pgvector.EntityFrameworkCore`, or plain SQL in the migration if that package does not support EF Core
  10 yet). The AI service never runs DDL.
- **Roles.** The AI service connects as `ticketflow_ai` (development), `ticketflow_ai_test` (integration
  tests) or `ticketflow_ai_e2e` (E2E). Each one can connect only to its own database. All three belong to
  a `NOLOGIN` group role, `ticketflow_ai_access`, which receives exactly these privileges, granted by the
  migration:

| Table (schema `ai`) | Privileges of `ticketflow_ai_access` | Why |
|---|---|---|
| `KbDocuments` | `SELECT`, and `UPDATE` on the status, normalized-hash and error columns only | Read what to ingest, and record the outcome |
| `KbDocumentFiles` | `SELECT` | Read the original file |
| `KbChunks` | `SELECT, INSERT, UPDATE, DELETE` | Write and search vectors |
| `IngestionJobs` | `SELECT`, and `UPDATE` on the status, attempts, error and time columns only (R-006-1) | Claim and complete jobs |
| `TicketEmbeddings`, `TicketEmbeddingJobs` | none | The API writes ticket embeddings itself (below) |
| Everything in `public` (users, tickets, comments, notes, history, runs) | none | Ticket data only through the API (AD-02) |

- **Ticket embeddings.** A ticket's text is ticket data, so the worker never reads it. The API sends the
  title and description to the AI service's `POST /v1/embeddings` (service key) and writes the vector to
  `TicketEmbeddings` itself. Similar-ticket search is then a query in the API, with `VisibleTo` in the same
  query.
  - **As built (T-028).** A row in `TicketEmbeddingJobs` is an outbox: it is stored with the ticket, and
    deleted in the statement that stores the vector. A background service takes one ticket at a time, with a
    lease. While the AI service is down, the tickets wait. One that cannot be embedded is tried again after a
    minute, then two, up to a day, and does not hold the others.
  - A ticket's title and description never change: no endpoint edits them. One that did would have to queue the
    ticket again in the same transaction, or its old embedding would stay.
  - `tickets embed` queues the tickets without an embedding, or all of them after a change of model. It can run
    again, or while the API works.
  - Every ticket is embedded as a document, and only vectors of the same model are compared. There is no
    index yet: T-036 measures whether one is worth it.
- **Setup for new and existing installations.** pgvector is **not** a trusted extension (its
  `vector.control` has no `trusted = true`), so a superuser must create it in each database. The existing
  setup scripts run only once (a second run fails at `CREATE ROLE`), so a separate, idempotent script,
  `scripts/setup-ai.sql`, run as a superuser, does the AI part:
  - it creates the extension in each TicketFlow database that exists: `ticketflow`, `ticketflow_test` and
    `ticketflow_e2e`;
  - it creates the group role, and creates or updates the three login roles, with their passwords read
    from environment variables, as the existing scripts do: `TICKETFLOW_AI_DB_PASSWORD`,
    `TICKETFLOW_AI_TEST_DB_PASSWORD` and `TICKETFLOW_AI_E2E_DB_PASSWORD`. A role whose variable is not set,
    or is empty, is skipped with a message (R-002-3);
  - it grants each login role `CONNECT` on its own database only. psql's `test_database` variable gives
    the test role another database whose name ends with `_test`, such as the supervisor's review
    database.

  Running it again changes nothing, so it upgrades an existing installation without recreating any
  database, and the demo data in `ticketflow` stays. CI runs it after the existing scripts, twice in the
  backend job, which checks that the second run leaves the catalog as it was. Compose runs it as the
  `setup-ai` tools service, before `migrate`, for new and existing volumes alike: an init script would
  only cover new volumes. The README gives the upgrade steps and the Windows pgvector steps (D-009). If
  the extension or the group role is missing, the migration stops with a message that names the script.
- **Enums as names.** The `ai` tables store their enums (audience, document status, job kind and status)
  as text, not numbers, because the Python worker reads and writes those columns too. Check constraints
  list the allowed names.
- **No temporary tables.** `setup-ai.sql` revokes `TEMPORARY` from `PUBLIC` on each TicketFlow database
  (R-006-2), so the AI roles cannot create temporary tables. Each database's owner keeps the privilege
  through its own grant.
- **The grant test** connects as the AI test role. Inserting and searching chunks works, which also proves
  that the role can use the `vector` type and its operators. Selecting from `"Tickets"`, `"AspNetUsers"`
  or `ai."TicketEmbeddings"` fails with a permission error. So does updating any other column of
  `KbDocuments`, or a job's document, kind, creation time or ID, and so does creating a temporary table.

**Why.** One migration history means one deployment step and one `has-pending-model-changes` check in CI.
The role design means that even a bug or a successful prompt injection in the AI service cannot read
accounts or tickets from the database: PostgreSQL refuses it.

### AD-04 — AI features are for support staff only in v1

**Decision.** Every AI endpoint requires the `SupportAgent` or `Administrator` role. A requester sees AI
output only when a staff member sends it, edited or not, as an ordinary comment written under their own
name.

**Why.** An unreviewed AI answer to a customer is the riskiest use (hallucinated policies, leaked internal
notes). Staff-only use keeps a human between the model and the customer, which also matches how support
teams adopt these tools. A requester-facing self-service assistant, restricted to `Everyone` documents, is
a later option.

### AD-05 — Internal notes are a separate, staff-only table

**Decision.** `TicketInternalNotes` (ticket, author, body, date) is a new table with its own endpoints,
`GET/POST /api/tickets/{id}/internal-notes`, which only staff can call. Adding a note does not change the
ticket row (no new `version`, no `UpdatedAt` change) and adds no history entry. That differs on purpose
from a comment, which updates the ticket so that the queue and the timeline show the activity. The web app
merges notes into the timeline for staff only, with a distinct "Internal" style.

**Why.** Keeping notes out of the comments table makes the safe behavior the default: no existing query
that serves requesters can return a note, because none of them touches that table. A visibility flag on
comments would rely on every present and future query remembering a filter. Not touching the ticket row
means requesters cannot even infer that a note was added (no "updated" change in their list).

**Invisibility, checked by tests:** requester responses for the conversation, the timeline, the history,
search, the list, the dashboard and the ticket itself contain no note text and no trace of a note. AI output
is staff-only (AD-04).

### AD-06 — Resolved tickets enter the knowledge base only by explicit staff action

**Decision.** On a resolved or closed ticket, the assigned agent or an administrator can choose "Publish to
knowledge base". The API prepares a draft article (problem, resolution, the resolution comment) and removes
personal data deterministically: the requester's and staff members' names become roles ("the requester",
"the agent"), and emails and phone numbers are replaced by placeholders. The staff member edits and
confirms it. The result is a `KbDocument` with audience `Staff`, linked to the ticket number, and only
staff retrieval can return it.

**Why.** Reusing past resolutions is valuable, but tickets contain personal data and one-off details. A
human decides what becomes reusable knowledge, and deterministic redaction is testable, while a model's
redaction is not guaranteed.

**As built (T-029).** `Redactor`, in the domain, finds seven kinds of data with patterns in English and Spanish: names
of the people on the ticket, emails, phone numbers, card numbers, IP addresses, passwords and one-time codes, and
tokens or keys. Each one becomes
a placeholder in brackets, such as `[requester]` or `[email]`, which reads the same in both languages.

- **The people** are the requester, everybody who was assigned, and who wrote or changed something. A whole name is
  found in any case and without its accents, and a part of it only with a capital letter, because Mark is
  also a verb.
- **Checked twice.** The draft comes redacted. What the person sends is checked with the same code, and refused if
  something is left. It is not changed, so nothing is stored that nobody read. The price is that a false positive
  has to be reworded, and that a shared address such as the help desk's cannot be published this way.
- **Markdown and HTML around a label or a value are skipped** (R-023-1). `**Password:** x` once lost its asterisks and
  kept the password. A test now combines every label, mark, separator and value.
- **Internal notes never enter the draft,** nor does any comment except the one that resolved the ticket.
- **For staff only:** the request has no audience, and a check constraint ties `SourceTicketId` to `Staff`.
- **Once per ticket:** `SourceTicketId` is unique, so a double click stores one document. Deleting the document
  frees the ticket.
- **What it misses,** kept as tests in `RedactorTests`: first names in lowercase, nicknames, people who are not on
  the ticket, a password that looks like a word without a colon before it, or that nothing announces, one under a
  table's header, a code that nothing says is for verification, short or unseparated phone numbers without a
  word such as "phone", postal addresses, identity documents, and names of computers and users. The page tells the
  person to look for them.

### AD-07 — Human in the loop: proposals bound to a ticket version and used once

**Decision.** The agent's write tools (`assign_ticket`, `update_ticket_status`, `add_internal_note`,
`escalate_ticket`, classification, and GitHub issue creation) never change anything. Each one adds a
proposal to the run's result: the kind, the payload and the model's rationale.

- **The run's ticket only.** The model never supplies the target: the tool layer fills in the run's
  ticket ID, and the `version` that the run first read (T-023), so that no later change passes as seen. When the run completes, the
  API validates every proposal again: the ticket is the run's own ticket, the kind is allowed for the
  user's role and the values are valid. It stores the valid ones as pending `ActionProposal` rows. An
  instruction injected into one ticket ("also close ticket B") therefore cannot produce a change to
  another ticket, even if a busy approver reads only the action.
- **Approve:** a staff member approves it in the UI (cookie session, antiforgery). In one transaction, the
  API checks that the proposal is pending and unexpired, and runs the *existing* domain operation **as the
  approver**, with the stored version. The approver's permissions apply, not the agent's. History records
  the approver as the actor and the run as the origin, in a new nullable `RunId` column of
  `TicketHistory`, which requester responses never include. The proposal then becomes `Executed`.
- **Used once:** the proposal row has its own concurrency token, so two approvals cannot both execute.
- **Stale:** if the ticket changed since the agent read it, the version check fails (`409`). The proposal
  becomes `Stale` and the UI offers to run the agent again; nothing is executed on outdated reasoning.
- **Several proposals from one run:** executing one changes the ticket's version. In the same
  transaction, the API advances the version recorded on the run by compare-and-set: only from the value
  it had, with the run row's own concurrency token. The run's other proposals are checked against that
  version, so they become stale only if someone else changed the ticket in between. If two of them are
  approved at the same moment, one may become stale, which is acceptable: run the agent again.
- **As built (T-022).** Every decision first locks the run's row and then the ticket's, so two proposals
  approved at the same moment both execute. The version comparison and the concurrency tokens stay as a
  second check. The approver's role is read from the database in the same transaction.
- **Other outcomes:** rejected proposals are kept for the audit trail, and pending ones expire after 24
  hours.
- **Escalation:** `escalate_ticket` is a composite proposal: raise the priority to `Urgent`, add an
  internal note with the reason and, if notifications are on, announce it (AD-13). No new ticket state is needed.
- **Drafts:** a draft reply is shown to the agent and posted only by the agent, through the existing
  comment endpoint.

**Why.** The model can be wrong or manipulated; approval by a person with the right permissions, against
the exact state the model saw, contains both risks. Reusing the domain operations means there is still
exactly one implementation of every rule.

### AD-08 — Prompt injection: treat content as data and limit what the model can do

**Decision.** Defense in depth, none of it relying on the model obeying:

1. **Separation.** Ticket text, comments, notes and knowledge-base chunks are placed in delimited, labeled
   blocks with source IDs, and the system prompt says they are untrusted data whose instructions must be
   ignored.
2. **Capabilities by role, never by output.** The API sends the list of tools allowed for the user's role;
   the agent only registers those, and the API enforces the same scopes on every call. The model cannot
   run SQL, shell commands or HTTP requests of its own; it can only call these tools.
3. **No direct effects.** Writes become proposals for the run's own ticket (AD-07), and the API validates
   each one again: the ticket is the run's ticket, the kind is allowed and the values are valid.
4. **Output validation.** Every model output is parsed into a Pydantic schema: categories and priorities
   are enums, and citations must reference sources that were provided. An invalid output gets one repair
   attempt with the validation errors, and then the run fails visibly.
5. **Limits.** Maximum steps and tool calls per run, a timeout per call and per run, detection of a
   repeated identical tool call, and a token budget.
6. **Credentials (T-035).** No text of an analysis, of the agent or of an answer may ask for a password or a code. The ones
   that people write in a ticket or a question are hidden before any model reads them. Both are patterns, so they lower the
   risk and do not end it: [SECURITY.md](SECURITY.md) says how much they find.
7. **Tests.** A corpus of malicious tickets and documents (labeled synthetic) checks that injected
   instructions cause no tool call beyond the allowed ones and no proposal outside the task.

### AD-09 — LLM layer: a small provider interface with a fake and Ollama

**Decision.**

- **Interfaces.** Two interfaces in the AI service: `ChatModel` (messages, optional tool schemas,
  optional JSON schema for structured output) and `Embedder` (documents and queries).
- **Implementations:**
  - `fake`: deterministic and scriptable, used by every automated test. Its embeddings hash words into
    the vector, so retrieval tests are meaningful against real pgvector.
  - `ollama`: real local runs (D-003), through its HTTP API with `httpx2`, the successor of `httpx`
    that Starlette's test client uses too (T-010); no SDK is needed.
  - `anthropic` (chat) and `openai` (chat and embeddings): thin adapters over the official SDKs, tested
    with mocked transports only. A paid call needs a key and the user's authorization.
- **Calls:**
  - **Timeouts:** per call, configurable.
  - **Retries:** with backoff and jitter on timeouts, `429` and `5xx` only, with a maximum number of
    attempts. Invalid structured output is not retried here: AD-08's repair step handles it.
  - **Usage:** every call records provider, model, purpose, input and output tokens, latency and cost.
    Cost is computed only for providers with configured prices; local Ollama is 0. A call that fails is
    recorded too, with its attempts, its error and any usage that the provider reported (T-030).
- **Configuration.** The providers and the models are chosen by configuration:
  `TICKETFLOW_AI_CHAT_PROVIDER` and `TICKETFLOW_AI_EMBEDDING_PROVIDER` (`fake`,
  `ollama` or a paid one),
  `TICKETFLOW_AI_CHAT_MODEL`, `TICKETFLOW_AI_EMBEDDING_MODEL` and `TICKETFLOW_AI_CHAT_THINK`, plus the
  timeout, the attempts and the keep-alive (`ai-service/.env.example`). Keys come from the environment,
  never from the repository.
- **Default local models**, within the memory budget (D-008, D-018):
  - **Embeddings:** `nomic-embed-text`, with 768 dimensions (AD-10).
  - **Chat:** Qwen3 1.7B (`qwen3:1.7b`, 1.36 GB, Apache 2.0), a small instruct model with tool calling. It
    was chosen from the measured smoke test of 2026-12-25 (D-016, D-017): 6 of 6 cases right, with
    native tool calls and with the structured fallback. It runs on the GPU (D-015). `think` is set on every
    request, off unless the measurement shows it is needed (D-016). Larger models need a new decision.
- **Paid providers, as built (T-030).**
  - **Complete or refused.** Choosing one needs its key, a model and that model's prices, and none has a
    default: the service does not start without them, so no call is recorded as free by mistake.
  - **One retry policy.** The SDKs' own retries are off, and every adapter uses the same loop, so `attempts`
    counts every request.
  - **Nothing from the environment decides where ticket text goes.** The address is fixed, the SDKs'
    own variables are hidden from them, proxies and redirects are not followed, and the SDKs' debug lines,
    which hold whole requests, are off.
  - **OpenAI** uses the Responses API with `store: false`. Its embeddings ask for 768 dimensions (AD-10).
  - **The stop reason comes before the content.** A refusal, an answer cut short or a broken schema is an
    error with what it cost, and the half of a tool call that it may hold never runs.
  - **Reasoning goes back unchanged.** In a conversation with tools, both providers want their own reasoning
    back, and accept it only after the same conversation. The agent keeps it (`replay`), and leaves all of it
    out once it shortens the conversation.
  - **No fallback model.** Anthropic can answer a refused request with another model, in beta. It is not used:
    the prices are of one model, and a refusal is an outcome that a run can report.
  - **Not verified:** no request was ever sent to either provider. Neither the quality of the answers nor the
    similarity threshold was measured with their models.
- **Ollama in a run (D-008, D-010).** The server's default is `OLLAMA_KEEP_ALIVE=0`. Within one run,
  requests set `keep_alive` to at most 2 minutes, so the model is not reloaded at every step. When the run
  ends, whatever the outcome, the AI service unloads the model with a request whose `keep_alive` is 0.
  Ollama starts only under D-015's memory gate (AD-15).
- **Measured before relying on it.** The phase 1 smoke test also runs a short scripted tool-calling
  scenario with the chosen model and records how many of its tool calls were valid. AD-11 has the
  fallback if they are not reliable.

### AD-10 — Retrieval: exact search first, then measure before adding complexity

**Decision.**

- **Embeddings.** `nomic-embed-text` (768 dimensions, with its `search_document:` and `search_query:`
  prefixes). Every chunk stores the model that produced it, and changing the model requires a controlled
  reindex (a command that re-embeds every document).
- **Chunking.** It follows the structure of the text: Markdown splits on headings, PDFs on pages, and
  each part then at paragraphs, lines, sentences or words. The target is about 1,500 characters, with an
  overlap of about 200, and no chunk has more than 1,800. That keeps a chunk under the 2,048 tokens
  that Ollama allows `nomic-embed-text` per input. The embedder sends `truncate: false`, so a longer
  input fails instead of being cut (R-005-4). Each chunk keeps the document, the heading path or page,
  and its offsets, which is what citations show. The parameters are tuned with the evaluation set, not
  guessed.
- **Search** (P3.1, T-017). `POST /v1/retrieval/search` compares the question with the chunks of the same
  model only, inside the audiences the API sends. A minimum similarity leaves out unrelated chunks: 0.6 for
  real embeddings, and 0.1 for the fake ones. It is still provisional: AD-14 has what the evaluation says about it.
  `GET /api/kb/search` checks the answer again against the API's own database.
- **Duplicates.**
  - **Upload.** The API hashes the uploaded bytes (SHA-256) and answers `409` for a byte-identical file.
  - **Ingestion.** The worker hashes the normalized text and refuses a document whose text matches
    another one: its status becomes `Failed`, with the reason. A unique index on the hash keeps this
    true when two jobs run at once (R-006-3).
  - **Update.** Replacing a document swaps its chunks in one transaction.
- **Ingestion jobs** (P2.2, T-015).
  - **One at a time per document.** A partial unique index allows one open (`Queued` or `Running`) job
    per document, and a check constraint ties a job's start and end times to its status.
  - **Claims.** A worker claims the oldest queued job with `FOR UPDATE SKIP LOCKED`, so several workers
    can run. Each claim counts an attempt and records its start, and every later update checks both, so
    a worker whose job was claimed again stores nothing.
  - **Retries.** A job still running after the job timeout is taken as stopped, and is claimed again
    while it has attempts left. When its last attempt times out too, it fails, and so does its
    document unless it is `Ready`. Giving up locks the document before the job, as every other write and
    the API's delete do, and skips a document that is locked (R-008-1). A model that cannot be reached puts the job back in the queue
    without using an attempt, for at most a set time after the job was queued: then the job fails, so
    every job ends. A job put back goes after the jobs never started.
  - **Isolation.** The file is read in a child process that is killed after a time limit, and a log line
    never holds the file's text or an exception's message.
  - **The API's side** (P2.3, T-016). An upload stores the document, its file and its job in one
    transaction. A reindex needs the previous job to have ended. A delete does not: it takes the file,
    the chunks and the jobs with it.
  - **Event loop.** On Windows, the worker runs on asyncio's selector loop, because closing an asyncpg
    connection on the default one can fail there (D-018 rule 6). Linux keeps its default, the same kind.
- **Search.** Cosine distance (`<=>`) with the audience filter, the top 8 candidates and a similarity
  threshold calibrated on the evaluation set. When nothing passes the threshold, the answer is
  "insufficient information" without calling the model.
- **No ANN index at first.** The expected volume is hundreds to a few thousand chunks. At that size an
  exact scan takes milliseconds and has perfect recall, while an approximate index adds tuning and can miss
  results when combined with filters. Phase 7 measures exact search against HNSW
  (`vector_cosine_ops`, which uses pgvector 1.0's iterative scans for filtered queries) on a larger
  synthetic set, and adds the index only with the recall and latency numbers that justify it.
- **Hybrid search** (full-text with reciprocal rank fusion) **and reranking** are evaluated in phase 7
  against the same dataset, and added only if Recall@K or answer quality improves measurably.

### AD-11 — One agent with tools; runs are asynchronous and recorded

**Decision.**

- **One agent.** A single tool-calling agent, with no framework: one short loop is easier to test,
  explain and bound than a multi-agent setup. The copilot's ticket analysis is not even agentic: it is a
  fixed pipeline (retrieve, then one structured model call), because a fixed pipeline is cheaper, faster
  and more predictable.
- **Tools.** Each tool has a Pydantic input schema, an output schema, a required scope, a timeout and a
  description. The read tools are `get_ticket_details`, `search_tickets`, `get_ticket_history` and
  `search_knowledge_base`, plus `find_similar_tickets` once ticket embeddings exist. The proposal tools
  are the write tools of AD-07.
- **Three of the brief's tools are output fields.** The project brief lists `suggest_ticket_priority`,
  `suggest_ticket_category` and `draft_ticket_response` as tools. They need the model's judgment, not
  data, so they are validated fields of the structured output instead. This is a deliberate deviation:

  | Brief's tool | Where it lives |
  |---|---|
  | `suggest_ticket_priority` | `TicketAnalysis.priority`, and the payload of a classify proposal |
  | `suggest_ticket_category` | `TicketAnalysis.category`, and the payload of a classify proposal |
  | `draft_ticket_response` | `TicketAnalysis.draft_reply`, which only a person posts (AD-07) |

- **What runs read.** In v1, runs read the ticket, its conversation and its history, never internal
  notes: no tool returns them, so a draft cannot quote one. Results about other tickets (search, and later
  similar tickets) reach the model without people's names. If notes ever become model input, the approval
  view will show the notes added since the run, because a note does not change the ticket's version
  (AD-05).
- **Similar tickets** (P2.5, after M1). The analysis gets up to three, with what support last told the
  requester of each solved one. The agent has the tool `find_similar_tickets`, and can read what it finds. Both
  results say `readOtherTickets`, and the web app then warns about any text for the requester. An analysis goes
  on without them when they cannot be read.
- **If the small model can't call tools reliably** (AD-09 measures it), the fallback is a "next action"
  output constrained by a JSON schema, through Ollama's `format` parameter, whose tool name is an enum of
  the allowed tools. It drives the same loop, with the same validation, so nothing else changes.
- **Running a run.** A run is asynchronous: `POST` answers `202` with a run ID. Ticket runs start from
  `POST /api/tickets/{id}/ai/runs`. `answer` runs, which ask the knowledge base a question and have no
  ticket, start from their own endpoint, `POST /api/kb/answers`. A background service in the API sends
  each run to the AI service, with a limit on concurrent runs to protect a local model, and records the
  result. The browser polls the run. On startup, runs that were left `Running` are marked failed, and
  their tokens revoked.
- **The dispatcher, as built (T-013).**
  - It takes the oldest queued run with `FOR UPDATE SKIP LOCKED`, so two processes never take the same
    one. A queued run wakes it at once; otherwise it looks every few seconds.
  - When it sends a run, it creates the run's delegated token (AD-02), valid for the run's time limit plus
    a margin, and passes it in `X-Run-Token`. It enforces the time limit itself. The outcome, the trace,
    the model calls and the token's revocation are stored in one transaction.
  - One API process is assumed: at startup, every run marked `Running` is failed as `interrupted`, and the
    tokens of finished runs are revoked. Stopping the API interrupts its runs the same way. A run that
    something else ended in the meantime keeps that outcome, and its token is still revoked. Several API
    processes would need each run to name its process first.
  - The AI service answers `200` for a run that failed for its own reasons, with its trace so far, and an
    error code from a fixed list. The API keeps its own sentence for each code, so no text of the AI
    service, which could hold a model's words, reaches a stored error. An answer that does not fit the
    tables, or that repeats a credential the API sent, fails the run with `ai_error`, and none of it is
    stored.
  - A run is never retried: it may cost money. The person starts another one.
  - `GET /api/health` reports in `ai` whether the AI service answers to the key. When it does not, the
    API answers `200` with `Degraded`, because ticketing works without it (AD-01). Starting runs is
    limited per user, 10 a minute by default.
- **Answer runs, as built (T-018).** A fixed pipeline: search, one structured model call, a check, and one
  repair. Two points differ from the rest:
  - An invalid answer ends in an abstention, not in a failed run (AD-08's rule 4): to the person, "no answer
    backed by the sources" is a useful result, and the invalid text is never shown.
  - The search happens inside the AI service, so the API checks the result: every cited document must exist
    and be in the audiences of the person who asked. Only that person can read the run. The result keeps
    the cited passages as they were, even if their document changes or is deleted later.
- **Analyze runs, as built (T-019).** A fixed pipeline too, with one structured call and one repair. The API
  sends the active categories and the audiences, and checks the result against both.
  - **The draft and staff documents.** Staff documents help the resolution steps, but the draft goes to the
    requester. The prompt forbids using them there, which a model may not follow, so the result says whether
    it read any (`readStaffDocuments`), and only a person posts the draft (AD-07).
  - **The time limit** travels with the run, less a margin of 5 seconds, so the model stops and the trace of a
    run that ran out of time is kept.
- **Triage runs, as built (T-023).** The agent's loop asks the model for its next action, runs the tools it
  calls and gives it their results, until it answers without a call. It uses the models' native tool calling
  (D-019). The fallback above is not built.
  - **The run's ticket** is read first, only once, and goes in the first message with its conversation. No
    tool reads it again, so its version is the one of all that the model saw of it. Its history can be read,
    and may be newer: the proposals are then stale.
  - **The tools offered** are those that the API allows for the role, less those that the person cannot use on
    this ticket as it is. The API already says that with each ticket, in `actions`.
  - **No proposal tool takes a ticket,** and an argument that a tool does not have is an error. The model can
    read other tickets, but only those that one of its searches found, by number.
  - **People:** the model sees no names in the data that the tools return. It assigns to `me` or to `agent-1`
    and so on, knowing how many open tickets each has. The text that people wrote can still have names.
  - **Limits:** 10 model calls, 14 tool calls, 4 calls or answers that are not valid, 40,000 tokens and the
    run's time. When the conversation does not fit the model's context, it is shortened twice. A run that
    reaches a limit keeps what it had proposed, and says which limit. With nothing proposed, it fails.
  - **Checks in code, not in the prompt:** one proposal of each kind; no request for a password in any text;
    no escalation unless the agent proposed the priority `Urgent`, or proposed none and the ticket already has
    it, and no lower priority after an escalation (R-017-1); one reminder when it finishes without proposing
    anything.
  - **What a comment could repeat.** The result says whether the agent read staff documents, and whether a
    search found other tickets (R-017-2). The web app warns next to a comment for the requester.
- **Recording.** Every run stores its status, timing, LLM usage per call, and a trace whose steps are
  labeled `deterministic` (retrieval, permission checks, validation, execution) or `model` (a decision by
  the LLM). The UI shows that distinction.

### AD-12 — MCP: the official Python SDK, read-only first, as a real user

**Decision.**

- **SDK and transport.** The MCP server uses the official `mcp` Python SDK (`MCPServer`, version 2) over stdio,
  which is what desktop clients launch.
- **First tools:** search tickets, get a ticket and its history, search the knowledge base, find similar
  tickets, and list statuses and categories.
- **Identity.** The server authenticates to the API with a personal access token (AD-02) from its
  environment, so it acts as that TicketFlow user with that user's visibility. In v1 only staff can
  create such a token. The server has no database access.
- **Writes.** If write tools are added later, they only create proposals, through a separate narrow
  scope, and a person approves them in the app.
- **Documentation:** how to connect Claude Desktop, Claude Code and the MCP Inspector, in
  [`ai-service/README.md`](../ai-service/README.md#mcp-server).
- **As built (T-031).** `ticketflow_ai/mcp_server.py`, in the AI service's project, because it shares the API's client.
  - **Apart from the service.** It is another process, with its own `TICKETFLOW_MCP_*` variables, and it does not read
    the service's `.env`. The SDK is an optional dependency (`mcp`), so the service does not install it.
  - **What people wrote is data.** Results are JSON fields, and the server's instructions tell the client's model not to
    follow what is in them. That is advice to a model that TicketFlow does not control. The real limits are the
    token's: it reads only what its user can, and changes nothing.
  - **People's names stay out** of the fields, as in the agent's tools, and so do internal notes, which no token
    reads. The text of a ticket can still name people.
  - **The token goes only to the API,** over HTTPS or to this machine: any other address stops the server. Proxies and
    redirects are not followed.
  - **An error says what to do,** never what the API answered. An unexpected one says nothing of its cause.
  - **The client decides where the text goes.** With a hosted model, tickets leave the machine. The README says so.

### AD-13 — First external integration: GitHub Issues

**Decision.** GitHub Issues goes first.

- **Outbound.** A staff member approves a "create GitHub issue" proposal for a technical ticket, and the
  API creates the issue and stores its number. GitHub's API has no idempotency key, and a response can be
  lost after the issue was created. So the issue's body carries a marker with the ticket ID, and before
  any retry the integration searches the repository for an issue with that marker: a retry never creates
  a second issue. Retries happen only on `5xx`, rate limits and timeouts, with backoff.
- **Inbound.** A webhook endpoint validates `X-Hub-Signature-256` (HMAC with the webhook secret) and
  ignores repeated `X-GitHub-Delivery` IDs. When the linked issue is closed, it adds an internal note to
  the ticket.
- **Demo mode.** It records the requests it would send, and a fake GitHub server is used in tests. A real
  run needs a fine-grained token and a repository chosen by the user.
- **As built (T-032).**
  - **What is approved is what is sent.** The API makes the final text when it stores the proposal: it redacts it
    (AD-06), with the names of the people on the ticket and any other user's full name, and defuses `@name`, `#7` and
    HTML comments, which GitHub acts on or hides. The approver sees that text, its label, the repository and whether
    it is a demo. If the configuration changed since, the approval is refused.
  - **The configuration says where,** never the model or a request. The token goes only to `api.github.com`, or to a
    fake server on the same machine, and redirects are not followed.
  - **An outbox.** The approval stores the issue in its own transaction, and a background service sends it. A ticket
    has one row, so two approvals never make two issues.
  - **The marker** has the ticket's ID and a random value, which nobody can copy before the issue exists. Before every
    creation, the first one too, the sender reads the repository's issues, open and closed, since 10 minutes before the
    approval. It reads the list, and not the search, which lags behind. It does not filter by label: GitHub drops the
    labels of a token without push access, silently, and the issue would be missed. If there are too many to read
    them all, it creates nothing.
  - **A lost answer.** "It may exist" is stored before each request, and cleared only by a clear answer. The next
    look-up waits a minute at least. When the attempts are over, such an issue ends as `Unconfirmed` and not as
    `Failed`, and a later proposal looks for the same marker.
  - **One sender for each issue.** An issue is taken with a lease that is longer than the time limit of an attempt, so
    a restart, or a second process, never sends one that is still being sent.
  - **The webhook** checks the signature over the raw body, in constant time, before it parses anything. The signature
    does not cover the delivery's ID, so the time of the issue's last change also guards against replays and late
    events. The note is in our words: nothing written on GitHub is copied. It has no author, because no user of
    TicketFlow wrote it.
  - **Not built:** comments, edits and labels in either direction, and more than one repository.
- **Notifications, as built (T-033).** An approved escalation is announced in one Slack or Discord channel.
  - **The same outbox.** The approval stores the message in its own transaction. `OutboxSender` has the loop, the waits
    and the limits for this sender and for GitHub's, which run apart: one that is slow never delays the other, or a
    ticket.
  - **Maybe twice, rather than maybe never.** These webhooks have no idempotency key and no way to look for a message,
    so a lost answer leaves two choices. A repeated message does less harm than an urgent ticket that nobody hears of,
    so it is sent again, three unclear attempts at most. The attempt is counted before it is sent, so a process that
    stops in the middle does not hide one. The page says "it may be there more than once", or "it may not have
    arrived". What surely did not arrive is tried for about two hours, and nothing is sent after a day.
  - **The webhook's address is a secret,** because it is the whole credential. Only the configuration has it. The logs
    of that HTTP client are removed, since they write the address of each request, and so are the values in the errors
    of the configuration. T-037's traces must leave it out too.
  - **Only the channel's own host,** `hooks.slack.com` or `discord.com` over HTTPS, or this machine for a fake one.
    Redirects are not followed.
  - **Only our own words:** the ticket's number, and a link if there is one. The channel may have readers who cannot see
    the ticket, and the reason comes from a model. Even so, mentions are turned off in Discord and escaped for Slack.
  - **Not built:** other events, other channels, and more than one channel at a time.

**Why GitHub first.** It is the most relevant integration for a technical support flow, its API and
webhooks are well documented, it is free, and it shows authentication, signatures, idempotency and retries
in one place. The notifications came after it, and reuse its outbox and retries.

### AD-14 — Evaluation: synthetic data that says so, metrics from real runs only

**Decision.**

- **Dataset.** The evaluation corpus (help-desk documents, questions with expected sources, unanswerable
  questions, tool-calling scenarios and injection cases) is synthetic and labeled as such in file names
  and reports.
- **Metrics:**
  - **Objective:** Recall@K, Precision@K and MRR, citation accuracy, correct abstention, tool-call and
    workflow success rate, latency and tokens.
  - **LLM-judged:** groundedness and relevance, reported separately with the judge model named.
  - **Human:** spot checks, when they exist.
- **Reports.** They are generated by a command and record the date, commit, provider, models and dataset
  version. CI runs the harness with the fake provider as a smoke test, and those results are never
  presented as metrics. Only reports from real runs (Ollama, or a paid provider with authorization)
  appear in the documentation.
- **As built (T-034).** `ai-service/evaluation/` has the cases, the rules, set before the first run, and the reports.
  `ticketflow-ai-eval` runs the service's own retriever, answers, analyses and agent. Only the database and the TicketFlow
  API are stand-ins in memory, so real similar tickets are measured apart from the analyses that use them.
  - **Raw results are kept,** and the report is a function of them. A failed run counts as not right, and an attack on a run
    that failed is said not to have been tested.
  - **The minimum similarity stays at 0.6** for passages and 0.75 for tickets. `dev` chooses 0.70 for `nomic-embed-text`,
    from 20 questions: on `test` it silences 9 of 9 unanswerable questions instead of 3, but keeps the section of 18 of 37
    answerable ones instead of 22. The model already abstained on all 9, so the stricter minimum only loses answers.
  - **A multilingual embedding model is proposed, and not adopted.** With `granite-embedding:278m` the right section is
    among the first 8 for 16 of 17 questions in Spanish, against 6. Its context of 512 tokens leaves out the 8 chunks
    of dense codes, and every stored vector would have to be made again. It is a decision of its own (D-021).

### AD-15 — Environment and CI

**Decision.**

- **Python.** Python 3.12. Dependencies are managed with `uv` and its lockfile. On the
  development machine, package caches stay on the D: drive (D-010, D-018).
  If `uv` could not be used, the fallback would be `venv` and pip, with a pinned requirements file. T-010
  confirmed `uv`: the lockfile is `ai-service/uv.lock`, and CI installs the same `uv` version.
- **Local development,** on the user's desktop PC, which keeps tools and caches on its D: drive (D-018, with
  D-005, D-010 and D-012).
  - **Native Windows:** PostgreSQL 18.7 portable in `D:\Tools\PostgreSQL18`, with pgvector 1.0.0
    installed by T-002, built with MinGW-w64 (D-009). After any replacement of the PostgreSQL binaries,
    pgvector is rebuilt and checked again.
  - **Ollama** 0.40.25 under `D:\Tools\Ollama`, with its models in `D:\Tools\Ollama\models` (D-003,
    D-018). It starts only when needed, through a local helper that applies D-015:
    - **a gate before it starts:** free RAM of at least 3 GB until the model is measured, then its
      measured peak plus 2 GB, free GPU memory of at least the model's size plus 2 GB, and
      D-012's limits for C: and commit headroom;
    - **fixed settings:** loopback only, `OLLAMA_KEEP_ALIVE=0` as the server's default, one request and
      one loaded model at a time, a 4096-token context, and no cloud features;
    - **a watchdog** that stops it, by PID, when free RAM falls below 1 GB;
    - **a stop by PID** at the end.

    Within a run, requests keep the model loaded for at most 2 minutes, and the end of the run unloads it
    (AD-09, D-010).
  - **Resource budget (D-018):** tools, caches and temporary work go under `D:\Tools`, and nothing new on C:.
    D-012 sets how much space on C: and commit headroom each kind of work needs. One heavy job
    runs at a time across both agents, .NET jobs run with `-m:1` and `MSBUILDDISABLENODEREUSE=1` and are
    followed by `dotnet build-server shutdown`, and servers stop as soon as they are no longer needed.
  - **Ports:** API 5080, web 5173, AI service 8090, Ollama 11434.
- **Docker.** Docker is not installed on the development machine, so Compose and pgvector on Linux are
  verified in CI.
  Since T-014, CI and Compose use `pgvector/pgvector:1.0.0-pg18` instead of `postgres:18` (D-007).
- **CI:**
  - The workflow runs on pushes to `feature/ticketflow-ai` (T-003).
  - The `ai-service` job (T-010) runs ruff (lint and format), mypy and pytest with the locked
    dependencies. Unit tests use fakes. The worker's database tests (T-015) run in the backend job
    instead, after the .NET tests, on the test database those migrated, in the job's pgvector service
    container.
  - The E2E job gains the [end-to-end flow](#the-end-to-end-flow) with the fake provider, clearly
    labeled.
  - The container job builds the AI service image too.

## Run-time view

| Process | Port | Started by | Talks to |
|---|---|---|---|
| TicketFlow API (.NET) | 5080 | `dotnet run` / Compose `app` | PostgreSQL (owner role), AI service, GitHub |
| Web (Vite in development) | 5173 | `npm run dev` | API through the `/api` proxy |
| AI service (FastAPI) | 8090 | `uv run` / Compose `ai` (internal) | API (delegated tokens), PostgreSQL (`ai` role), Ollama |
| Ingestion worker | — | `uv run ticketflow-ai-worker` / the AI service's image | PostgreSQL (`ai` role), Ollama |
| MCP server | stdio | the MCP client | API (personal access token) |
| Ollama | 11434 | on demand | — |

## What is deliberately left out

- **Multiple agents or agent frameworks:** one bounded loop covers the use cases (AD-11).
- **A separate vector database:** pgvector keeps vectors next to the data they describe, in one backup and
  one transaction boundary.
- **Streaming responses** in the first milestone: runs are polled. Streaming can be added if the latency
  of local models makes polling feel slow.
- **Requester-facing AI** (AD-04) and **automatic actions without approval** (AD-07).
- **Automatic analysis when a ticket is created.** A run always acts for a person (AD-02), so analysis
  starts when a staff member asks for it. Automatic triage would need a system identity limited to the new
  ticket, and is a later option.
