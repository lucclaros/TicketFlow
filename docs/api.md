# API guide

The running application describes itself in OpenAPI. This guide explains the rules behind the endpoints.

| Where | What |
|---|---|
| <http://localhost:5080/scalar/v1> | Interactive reference (Development only) |
| <http://localhost:5080/openapi/v1.json> | OpenAPI document (Development only) |

Start the API as described in the [README](../README.md#run-the-application) to open them. They are not served in
Production, so the container image does not include them.

## Endpoints

The web app calls these endpoints with its session cookie. Some reads also accept an
[access token](#access-tokens).

| Endpoint | Description |
|---|---|
| `GET /api/health` | `{ status, database, ai }`: `200` when the database answers a query, `503` otherwise; see [Health](#health) |
| `GET /api/auth/antiforgery` | `200` with `{ token, user }`: the token for write requests and the account it belongs to (`user` is `null` when anonymous) |
| `POST /api/auth/register` | Creates a Requester: `201`, `400`, `409`, `429` |
| `POST /api/auth/login` | Starts a session: `200`, `400`, `401`, `429` |
| `POST /api/auth/logout` | Ends the session: `204`, `400`, `401` |
| `GET /api/auth/me` | Current user: `200` or `401` |
| `GET /api/access-tokens` | Your personal [access tokens](#access-tokens), without their values (staff only): `200`, `401`, `403` |
| `POST /api/access-tokens` | `{ name, scopes, expiresInDays }`: creates one and shows it once (staff only): `201`, `400`, `401`, `403`, `409` |
| `DELETE /api/access-tokens/{id}` | Revokes one of yours (staff only): `204`, `400`, `401`, `403`, `404` |
| `DELETE /api/access-tokens` | Revokes all of yours (staff only): `204`, `400`, `401`, `403` |
| `GET /api/dashboard/summary` | Counts over the visible tickets, see [Dashboard](#dashboard): `200`, `401` |
| `GET /api/categories` | Categories available for new tickets: `200`, `401` |
| `GET /api/tickets` | One page of visible tickets as `{ items, page, pageSize, totalCount }`, see [Finding tickets](#finding-tickets): `200`, `400`, `401` |
| `POST /api/tickets` | Creates a ticket (Requester only): `201`, `400`, `401`, `403` |
| `GET /api/tickets/{id}` | A visible ticket: `200`, `401`, `404` |
| `GET /api/tickets/{id}/similar` | [Similar tickets](#similar-tickets) (staff only): `200`, `400`, `401`, `403`, `404` |
| `GET /api/tickets/{id}/article` | The ticket's [article](#article-from-a-ticket) and whether you can publish one (staff only): `200`, `401`, `403`, `404` |
| `GET /api/tickets/{id}/article/draft` | A draft without personal data (assigned agent or administrator): `200`, `401`, `403`, `404`, `409` |
| `POST /api/tickets/{id}/article` | `{ title, body }`: publishes it for support staff (assigned agent or administrator): `201`, `400`, `401`, `403`, `404`, `409` |
| `GET /api/tickets/{id}/history` | What happened to a visible ticket, oldest first: `200`, `401`, `404` |
| `GET /api/tickets/{id}/comments` | The conversation of a visible ticket, oldest first: `200`, `401`, `404` |
| `POST /api/tickets/{id}/comments` | `{ body, version }`: `201` with `{ comment, ticket }`, `400`, `401`, `403`, `404`, `409` |
| `GET /api/tickets/{id}/internal-notes` | Support staff only: the ticket's internal notes, oldest first: `200`, `401`, `403`, `404` |
| `POST /api/tickets/{id}/internal-notes` | Support staff only. `{ body }`: `201` with the note, `400`, `401`, `403`, `404` |
| `GET /api/agents` | Who tickets can be assigned to (staff only): `200`, `401`, `403` |
| `PUT /api/tickets/{id}/assignee` | `{ assigneeId, version }`; `null` unassigns: `200`, `400`, `401`, `403`, `404`, `409` |
| `PUT /api/tickets/{id}/classification` | `{ categoryId, priority, version }`: same codes |
| `POST /api/tickets/{id}/status` | `{ status, comment?, version }`: same codes |
| `POST /api/tickets/{id}/ai/runs` | `{ kind }`: queues an [AI run](#ai-runs) (staff only): `202`, `400`, `401`, `403`, `404`, `429`, `503` |
| `GET /api/tickets/{id}/ai/runs` | The ticket's latest 50 runs, newest first (staff only): `200`, `401`, `403`, `404` |
| `GET /api/ai/runs` | The latest 50 runs of every ticket and of your own questions, newest first (staff only): `200`, `401`, `403` |
| `GET /api/ai/metrics` | The [numbers](#ai-metrics) of everyone's runs of the last 30 days (staff only): `200`, `401`, `403` |
| `GET /api/ai/runs/{id}` | A run, with its trace and usage (staff only): `200`, `401`, `403`, `404` |
| `POST /api/ai/proposals/{id}/approve` | Executes what a run proposed, as you (staff only): `200` with `{ proposal, ticket }`, `401`, `403`, `404`, `409` |
| `POST /api/ai/proposals/{id}/reject` | Rejects it (staff only): `200` with the proposal, `401`, `403`, `404`, `409` |
| `GET /api/tickets/{id}/github-issue` | The ticket's [GitHub issue](#github-issues), as `{ issue }` (staff only): `200`, `401`, `403`, `404` |
| `GET /api/tickets/{id}/escalation-notification` | The [notification](#escalation-notifications) of the ticket's last escalation, as `{ notification, next }` (staff only): `200`, `401`, `403`, `404` |
| `POST /api/integrations/github/webhook` | For GitHub only, with its signature: `204`, `400`, `401`, `403`, `404`, `413` |
| `POST /api/kb/answers` | `{ question }`: queues an answer [run](#ai-runs) (staff only): `202`, `400`, `401`, `403`, `429`, `503` |
| `GET /api/kb/search` | The [knowledge-base](#knowledge-base) passages nearest to a question, as `{ items }` (staff only): `200`, `400`, `401`, `403`, `429`, `503` |
| `GET /api/kb/documents` | One page of [knowledge-base](#knowledge-base) documents as `{ items, page, pageSize, totalCount }` (staff only): `200`, `400`, `401`, `403` |
| `POST /api/kb/documents` | Uploads a document (administrators only): `201`, `400`, `401`, `403`, `409`, `415` |
| `GET /api/kb/documents/{id}` | A document as `{ document, jobs, chunks }` (staff only): `200`, `401`, `403`, `404` |
| `DELETE /api/kb/documents/{id}` | Deletes a document with its file, chunks and jobs (administrators only): `204`, `400`, `401`, `403`, `404` |
| `POST /api/kb/documents/{id}/reindex` | Queues a reindex (administrators only): `202`, `400`, `401`, `403`, `404`, `409` |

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
Indexes and query plans are described in [query-performance.md](query-performance.md).

### Similar tickets

`GET /api/tickets/{id}/similar?limit=5` returns the tickets that are about the same thing as this one, solved or
not, as `{ ready, items }`. It compares their titles and descriptions by meaning, not by exact words.

- Each item has `id`, `number`, `title`, `status`, `categoryName` and `similarity`, from 0 to 1, the most similar
  first. Tickets less similar than `TicketEmbeddings:MinSimilarity` are left out. `limit` goes from 1 to 20.
- `ready` is `false` until the AI service has embedded this ticket, which happens in the background after the
  ticket is created. A similar ticket that still waits is not in the list.
- For support staff only, or an access token with the `tickets:read` scope.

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
- **Internal notes** are what support staff write for each other. Any of them can write one, whoever has the
  ticket, and also on a closed one. A note changes nothing in the ticket: not its version, its date or its
  history. Requesters get no sign of it, and neither access tokens nor AI runs can read it.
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
- Every `POST`, `PUT`, `PATCH` and `DELETE` needs the `X-XSRF-TOKEN` header, except GitHub's webhook, which has a
  signature instead of a session. Request a new token after
  signing in or out.
- The web app reads the account and the token from the same response, so a write is rejected if another
  tab changed the account in the meantime. Rejected writes are never resent automatically. The screen
  notices the change on the next request or reload, not on its own.
- The web app's reads are authorized by the cookie alone, so authenticated responses carry
  `X-TicketFlow-Account`.
  The web app discards a response produced for another account than the one on screen, along with
  that account's pages and drafts.
- Five failed sign-ins lock an account for 15 minutes. Sign-in and registration are limited to 10
  requests per minute per client address.

Known limitations: email addresses are not confirmed and there is no password reset; registration
reveals whether an email is taken; signing out removes the cookie from the browser but does not revoke
a copy of it. A deployment behind a reverse proxy will also need forwarded headers for the rate limit,
and persisted data protection keys.

### Access tokens

Access tokens are read-only bearer tokens for the AI service and for MCP clients (AD-02). An
[AI run](#ai-runs) gets a delegated token when the dispatcher sends it, and loses it when it ends. Support staff
create personal tokens for their own programs, on the app's "Access tokens" page or here:

- `GET /api/access-tokens` returns the user's personal tokens that were not revoked, newest first: `id`, `name`,
  `scopes`, `createdAt`, `expiresAt` and `expired`. Never a token's value.
- `POST /api/access-tokens` with `{ "name": "Desktop", "scopes": ["tickets:read", "kb:read"], "expiresInDays": 30 }`
  answers `201` with `{ id, token, expiresAt }`. **It is the only answer that has the value.**
  - The name has 1 to 100 characters. There is at least one scope.
  - **A personal token lives 1 to 90 days,** and `expiresInDays` is required. The service enforces the maximum, not
    only this endpoint.
  - A user has at most 20, expired ones included until they revoke them: one more gets `409` with code
    `access_token_limit`.
- `DELETE /api/access-tokens/{id}` revokes one, and `DELETE /api/access-tokens` all of the user's personal tokens.
  Both answer `204`, and the tokens stop working at once. A token of someone else, administrators included, or
  already revoked gets `404` with code `access_token_not_found`.

These endpoints need a session, and the writes an antiforgery token: a token cannot manage tokens. Requesters get
`403`. How every access token works:

- Send `Authorization: Bearer <token>`. A request with an `Authorization` header is evaluated with that
  header alone, and its session cookie is ignored. When the header is not one valid bearer token, the
  request is anonymous, and the endpoints that need a user answer `401`:
  - `WWW-Authenticate: Bearer error="invalid_token"` answers a bearer token that is unknown, expired or
    revoked, so the three cannot be told apart.
  - `WWW-Authenticate: Bearer` answers any other value.
- Only these endpoints accept a token, and they answer what the token's user sees in the web app,
  including `Mine` and the allowed actions:
  - with the `tickets:read` scope, `GET /api/tickets`, `/api/tickets/{id}`, `/api/tickets/{id}/similar`, `/api/tickets/{id}/history`,
    `/api/tickets/{id}/comments` and `/api/categories`;
  - with the `kb:read` scope, `GET /api/kb/search`.
- Every other endpoint, writes included, answers `403` with code `access_token_not_accepted`.
- A token without the endpoint's scope gets `403` with code `insufficient_scope`, and
  `WWW-Authenticate: Bearer error="insufficient_scope"` with the `scope` it needs.
- Tokens work only while their user is support staff. The user's role is read again on every request,
  so a demoted user's token gets `403` with code `staff_only` at once.
- A token is shown once, when it is created. Only its SHA-256 hash is stored. Tokens start with `tfd_`
  (delegated: one AI run) or `tfp_` (personal), followed by 256 random bits in base64url.

### AI runs

An AI run is work that the AI service does for a support agent or an administrator (AD-11). Requesters
cannot start or read runs. There are three kinds:

- `Analyze` reads a ticket and its conversation, never internal notes, and suggests how to classify, solve
  and answer it.
- `Answer` answers a question from the knowledge base, with its sources. It has no ticket.
- `Triage` is an agent that looks things up with tools, and proposes actions on a ticket for a person to
  approve. It changes nothing by itself.

- `POST /api/tickets/{id}/ai/runs` with `{ "kind": "Analyze" }`, or `Triage`, answers `202` with `{ id, status }`, where
  `status` is `Queued`, and a `Location` header with the run's URL. The run is sent in the background:
  read `GET /api/ai/runs/{id}` until its `status` is `Succeeded` or `Failed`.
- `POST /api/kb/answers` with `{ "question": "..." }`, of 1 to 500 characters, starts an `Answer` run and
  answers the same way. Only the person who asked can read the run: anyone else gets `404`.
- Both answer `503` with code `ai_not_configured` when the API has no AI service configured
  (`AiService:BaseUrl` and `AiService:ServiceKey`, see the [README](../README.md#ai-runs)), and `429` when the user
  has started more runs in the last minute than `RateLimiting:AiRunsPerMinute` allows (10 by default).
  The limit counts per user. An unknown kind, or a number instead of a name, gets `400`.
- Both lists of runs have, for each one, its `id`, `kind`, `status`, `requestedByName`, `createdAt`, `finishedAt`,
  `errorCode`, `ticketId`, `ticketNumber` and `question`. An `Answer` run has a question and no ticket; the
  others, the opposite. Other people's questions are in neither list.
- A run's statuses are `Queued`, `Running` (sent to the AI service), `Succeeded` and `Failed`. A
  successful run has a `result`.
- An `Analyze` run's `result` is a set of suggestions. Nothing in it changes the ticket:

| Field | Value |
|---|---|
| `summary`, `intent` | What happened, and what the requester wants |
| `category`, `priority` | One of the active categories, by name, and a priority |
| `missingInformation` | What support still has to ask |
| `escalation` | `{ needed, reason }`; `reason` is `null` when it is not needed |
| `resolutionSteps` | `{ text, citations }` in order. `citations` has the `chunkId` of the sources that a step comes from; without any, the step is the model's own idea |
| `draftReply` | A reply to the requester, for a person to edit. `null` when the model insisted on asking for, or sending, a password or a sign-in code: the trace says so. In a `summary`, an `intent` or a `reason`, a fixed sentence takes its place |
| `readStaffDocuments` | Whether the model read documents that requesters may not see. The draft could then repeat something from them: check it before sending |
| `readOtherTickets` | Whether the model read similar tickets, and how they were solved. The draft could repeat something from them too |
| `sources` | The cited passages, as in an `Answer` run |

- An `Answer` run's `result` is `{ answerable, reason, answer, sources }`:
  - With an answer, `answerable` is `true` and `sources` has the passages it cites, at least one. Each has
    `chunkId`, `documentId`, `title`, `heading`, `page`, `text` and `similarity`, as they were then.
  - Without one, `answerable` is `false`, and `reason` says why: `no_sources` (nothing is similar enough,
    and the model was not called), `not_in_sources` (the model found no answer in the passages) or
    `invalid_answer` (the model's answer cited nothing valid, even after one repair).
- A `Triage` run's `result` is `{ summary, stopped, readStaffDocuments, readOtherTickets, sources }`. What it
  proposes is in `proposals`.
  - `summary` is the agent's own words. They can claim something that it did not propose: `proposals` is what
    counts.
  - `stopped` is `null` when the agent finished. Otherwise `summary` is `null`, and `stopped` is the limit
    that ended the run after it had proposed something: `model_calls`, `tool_calls`, `failed_calls`, `tokens`,
    `time` or `context`. With nothing proposed, the run fails instead, with the code `agent_limit_reached`,
    `timeout` or `model_input_too_long`.
  - `sources` has the passages that the agent read, and `readStaffDocuments` says whether one of them is for
    staff only. `readOtherTickets` says whether it found other tickets. A comment proposed
    for the requester could then repeat something from them.
- `proposals` has the actions that a `Triage` run proposes, for a person to approve or reject. Each has an `id`, a `kind`, a `payload`, the model's `rationale`,
  a `status`, `createdAt`, `expiresAt`, `decidedByName` and `decidedAt`.

| `kind` | `payload` | Approving it |
|---|---|---|
| `Classify` | `{ categoryId, category, priority }` | Changes the category and the priority |
| `Assign` | `{ assigneeId, assigneeName }` | Assigns the ticket |
| `Status` | `{ status, comment? }` | Changes the status. The requester can read the comment |
| `InternalNote` | `{ body }` | Adds an internal note |
| `Escalate` | `{ reason }` | Raises the priority to `Urgent`, adds an internal note with the reason, and queues the [notification](#escalation-notifications) if they are on |
| `GitHubIssue` | `{ title, body, repository, label, demo, markerId }` | Queues the [issue](#github-issues), with exactly this text. With `demo`, it only keeps it |

  - Approving runs the ordinary operation as the person who approves, with their role and permissions at
    that moment. The history names them, and support staff also get the run's ID in `aiRunId`. An internal
    note that came from a proposal has it too, because the model wrote its text.
  - `status` is `Pending`, `Executed`, `Rejected`, `Stale` (someone else changed the ticket after the run
    read it) or `Expired` (24 hours without a decision). Executing one of a run's proposals does not make
    the others stale.
  - A `409` says why nothing was done: `proposal_decided`, `proposal_stale`, `proposal_expired`, or
    `proposal_not_possible` when the ticket's rules refuse it. In that last case, and with a `403`, the
    proposal stays pending: someone else may be allowed, or another proposal may have to go first.
- `steps` is the trace, in order. Each step has an `ordinal`, a `kind`, a `name`, a `summary` and a
  `durationMs`. `Deterministic` steps are code, such as a read or a check; `Model` steps are the model's
  decisions.
- `llmCalls` lists each model call with its provider, model, purpose, tokens, latency, attempts,
  cost in US dollars and `errorCode`, and `usage` adds them up, with `failedCalls`. Neither holds a prompt
  or an answer. A call that failed has a `model_…` code there, and the tokens that the provider reported,
  or 0. A run can recover from one: a succeeded run may have failed calls. A call that the run's time limit
  cut short is not in the list.
- A failed run has an `errorCode` and an `error`, a fixed sentence for that code. When the AI service
  reports the failure, the run keeps the steps and model calls it made before it failed:

| `errorCode` | Why the run failed |
|---|---|
| `ai_not_configured` | The AI service is not configured |
| `ai_unavailable` | The AI service could not be reached, or answered `502`, `503` or `504` |
| `ai_rejected` | The AI service refused the API's service key (`401` or `403`) |
| `ai_error` | The AI service answered another error, or an answer the API could not use |
| `timeout` | The run did not finish within `AiRuns:TimeoutSeconds` (120 by default) |
| `interrupted` | The API stopped while the run was in progress |
| `internal_error` | The API failed while running it; its logs say why |
| `ticket_not_found` | The ticket could not be read with the access of the person who started the run |
| `access_denied` | The API refused the run's access token, for example because its user lost the staff role |
| `api_unavailable` | The AI service could not reach the API |
| `api_error` | The API gave the AI service an answer it could not use |
| `model_unavailable` | The model could not be reached |
| `model_timeout` | The model did not answer in time |
| `model_rejected` | The model refused the request |
| `model_input_too_long` | The text was longer than the model can read at once |
| `knowledge_base_unavailable` | The AI service could not search the knowledge base |
| `model_output_invalid` | The model's answer did not have the expected shape |

How a run is sent:

- The AI service is told the run's time limit, less 5 seconds. It then stops the model, and the run keeps its
  steps.
- The dispatcher sends at most `AiRuns:MaxConcurrentRuns` runs at a time (1 by default), oldest first.
  The others wait as `Queued`.
- When it sends a run, it creates a delegated token of the person who started it, with the
  `tickets:read` scope, or `kb:read` for an `Answer` run, valid for the run's time limit plus `AiRuns:TokenMarginSeconds` (30 by default).
  The token travels in the `X-Run-Token` header of `POST /v1/runs`, apart from the service key, and is
  revoked when the run ends, whatever its outcome. The AI service reads the ticket with it, so the run
  sees exactly what its user sees (AD-02).
- A run gets the audiences of the person's role at that moment, and searches the knowledge base inside the AI
  service. A person who is no longer support staff gets `access_denied`. The API checks that every document it cites exists and may be read by them, and
  fails the run with `ai_error` otherwise.
- When the API starts, a run still marked as running was lost by a process that stopped: it fails as
  `interrupted`, and its token is revoked. One API process is assumed.
- The AI service's answer is checked before it is stored. An answer with an unknown code, a step that
  does not fit, or a credential the API sent fails the run with `ai_error`, and none of it is stored.

#### AI metrics

`GET /api/ai/metrics` adds up the runs created in the last 30 days, of everyone: from `since`, which counts,
to the moment of the request. They are 30 times 24 hours and not calendar days, so no time zone changes the
numbers. `since` is in UTC. It has numbers only: other people's questions count, and their text is never there.

- `kinds` has every kind of run, zeros included: `unfinished` (queued or running), `succeeded`, `failed`, and
  `p50Ms` and `p95Ms`, from the moment that a run was sent to its end. Only the runs that succeeded have a
  time there, and both are `null` without any.
- `abstained` counts the `Answer` runs that succeeded without an answer. The rate is over that kind's
  `succeeded`.
- `proposals` is `{ pending, executed, rejected, stale, expired }`, by what approving each one now would find.
- `models` adds up the model calls by `provider` and `model`: `calls`, `failedCalls` (also in
  `calls`), `inputTokens`, `outputTokens`, `cost`.
- `simulatedRuns` counts the runs that called the `fake` provider, which is for tests. Their times and tokens say
  nothing about a real model.

### Knowledge base

Support staff read and search the documents, and administrators add, delete and reindex them. Access
tokens are accepted only on the search.

**Search.** `GET /api/kb/search?q=…` finds passages by meaning, not by exact words.

- Ask in the documents' language. The current embedding model, `nomic-embed-text`, is meant for English: a
  question in Spanish found nothing in the English documents that cover it (R-011-2).
- `q` has 1 to 500 characters, and `limit` is 1 to 20, 8 by default.
- `items` has the best passages first: `chunkId`, `documentId`, `documentTitle`, `audience`, `heading`,
  `page` (PDF only), `text` and `similarity`, from 0 to 1. It is empty when nothing is similar enough.
- Only documents that the user's role may read are searched. The API computes the audiences, and checks
  the AI service's answer against its own database.
- `503` has the code `ai_not_configured`, `ai_unavailable`, `ai_rejected` or `ai_error`.
- `429` answers a user who has searched more in the last minute than
  `RateLimiting:KnowledgeBaseSearchesPerMinute` allows (60 by default), with the session and all their tokens together.
  The searches of an agent run count towards the person who started it.

Every `429` of the API, here and in sign-in, registration and AI runs, has the code `rate_limited`, and `Retry-After` with
the seconds to wait.

**Upload.** A `multipart/form-data` form:

| Field | Value |
|---|---|
| `file` | Markdown (`.md`, `.markdown`), text (`.txt`) or PDF (`.pdf`). The content must match the extension: a PDF starts with `%PDF-`, and the others are UTF-8 text without null characters |
| `title` | Up to 200 characters, without line breaks, control characters or characters that change the text's direction. The file's name without its extension by default |
| `audience` | `Staff` (default) or `Everyone` |

There are two limits, checked at different moments:

- **The file:** at most 5 MB (5,242,880 bytes), checked at the upload, which answers `400` with the
  error on `file`, whatever the file's size.
- **Its text:** at most 1,000,000 characters once normalized, and 300 pages for a PDF, checked at the
  ingestion. A longer file is accepted at the upload, and its document then becomes `Failed`, with the
  reason in `error`.

A file whose bytes another document already has answers `409` with the code `kb_document_duplicate`, and
that document's `documentId` and `documentTitle`.

**Ingestion.** A new document is `Pending`, with a queued job. The ingestion worker turns it into chunks
with embeddings, and it becomes `Ready` or `Failed`. Each document in a list has its `chunkCount` and its
`latestJob`. The detail has the latest 20 jobs, newest first, and every chunk's text and position,
without the embeddings. A job's `status` is `Queued`, `Running`, `Succeeded` or `Failed`.

**List.** Newest first. `status` (`Pending`, `Ready` or `Failed`) filters it; `page` starts at 1, and
`pageSize` is 20 by default, at most 100.

**Source ticket.** `sourceTicket` has the `id` and `number` of the ticket that the document was made from, or
`null`.

**Reindex.** The worker reads the stored file again and replaces the chunks. While the document has a job
that is queued or running, it answers `409` with the code `kb_job_open`. Deleting is allowed even then:
the worker stores nothing for a document that is gone.

### Article from a ticket

A resolved or closed ticket can become a knowledge-base document (AD-06). The assigned agent or an administrator
does it, and no access token can.

1. `GET /api/tickets/{id}/article` answers `{ canPublish, document }`. `document` is the ticket's article as
   `{ id, title, status }`, or `null`. Any support staff can read it.
2. `GET /api/tickets/{id}/article/draft` answers `{ title, body, replaced }`: the description and the comment that
   resolved the ticket, in Markdown. Internal notes and the other comments are never in it. `replaced` says how many
   times each `kind` was replaced: `Name`, `Email`, `Phone`, `Card`, `IpAddress`,
   `Password` (one-time codes too) or `Token`. Nothing is stored.
3. `POST /api/tickets/{id}/article` stores what the person wrote, up to 200 characters of `title` and 20,000 of
   `body`, and queues its ingestion.

- **The audience is always `Staff`.** The request has no field for it, and the database refuses another one.
- **The text is checked again.** If something still looks like personal data or a secret, the answer is `400` with
  the code `kb_article_not_redacted`, and `findings` with each `kind` and `text`. The server does not change the
  text, so what it stores is what the person read.
- **The check misses things.** AD-06 has the list. A person has to read the text.
- **`409`** has the code `invalid_state` (not resolved), `kb_ticket_published` or `kb_document_duplicate` (another
  document has the same text), these two with `documentId` and `documentTitle`.
- A ticket has one article at most. Once an administrator deletes the document, the ticket can be published again.
  Reopening the ticket leaves the article as it is.

### GitHub issues

A `Triage` run can propose an issue when `GitHub:Mode` is not `Off`, the ticket is not closed, and it has no issue
yet (AD-13). The assigned agent or an administrator approves it.

`GET /api/tickets/{id}/github-issue` answers `{ issue }`, which is `null` for most tickets. An issue has its `status`,
`repository`, `title`, `body`, `label`, `approvedByName`, `approvedAt`, `attempts`, `nextAttemptAt`, `errorCode`,
`error`, `number`, `url` and `isClosed`. `number` and `url` are only there for one that is on GitHub.

| `status` | Meaning |
|---|---|
| `Queued` | Approved, and not on GitHub yet. With an `error`, it is tried again at `nextAttemptAt` |
| `Created` | It is on GitHub |
| `Demo` | Demo mode: this is what would have been sent. There is no such issue |
| `Failed` | It is not on GitHub, and is not tried again. The agent can propose another |
| `Unconfirmed` | It may be on GitHub: a request had no answer, and it was not found later. A person has to look |

- **Tried again:** no answer, `408`, `5xx` and rate limits, 10 times at most, after 1 minute, 2, 4 and so on up to 2
  hours, or when GitHub says. Any other refusal is final.
- **The webhook** accepts `issues` events of the configured repository. When a ticket's issue is closed, support staff
  get an internal note without an author (`authorName` is `null`). It exists only in `Live` with a secret; otherwise
  it answers `404`. Its codes are `github_signature_invalid` (`401`), `github_repository_not_accepted` (`403`),
  `github_delivery_invalid` (`400`) and `github_delivery_too_large` (`413`, more than 1 MB). Repeated deliveries and
  events that say nothing new get a `204`.

### Escalation notifications

When `Notifications:Mode` is not `Off`, approving an `Escalate` proposal stores a message for the Slack or Discord
channel of the configuration, in the same transaction (AD-13). It is sent afterwards, and the approval never waits.

`GET /api/tickets/{id}/escalation-notification` answers `{ notification, next }`. `next` says where approving an escalation
announces it now, as `{ channel, demo }`, and is `null` when they are off. `notification` is `null` for most tickets. It has its
`status`, `channel` (`Slack` or `Discord`), `text`, `createdAt`, `attempts`, `nextAttemptAt`, `errorCode`, `error`,
`sentAt` and `mayBeRepeated`. No answer has the webhook's address.

| `status` | Meaning |
|---|---|
| `Queued` | Not confirmed yet. With an `error`, it is tried again at `nextAttemptAt` |
| `Sent` | The channel confirmed it at `sentAt`. With `mayBeRepeated`, an earlier attempt may have arrived too |
| `Demo` | Demo mode: this is what would have been sent. Nobody was told |
| `Failed` | It did not arrive, and is not tried again |
| `Unconfirmed` | It is not tried again, and may have arrived: at least one attempt had no clear answer |

- **Tried again:** `429`, `503` and failed connections, 8 times at most, after 1 minute, 2, 4 and so on up to an hour, or
  when the channel says. No answer, `408` and any other `5xx` are unclear: after three of those it stops.
- **Final:** any other answer, redirects among them, and 24 hours without success.

### Health

`GET /api/health` answers `{ status, database, ai }`.

| Field | Values |
|---|---|
| `status` | `Healthy`; `Degraded` when the AI service is configured but does not answer to the key; `Unhealthy` when the database does not answer |
| `database` | `Reachable` or `Unreachable` |
| `ai` | `Available`, `NotConfigured`, `Rejected` (the AI service refuses the API's key) or `Unavailable` |

Only an unreachable database answers `503`. Without the AI service, ticketing keeps working, so the
API answers `200` with `Degraded`. An API without an AI service configured is `Healthy`: AI is off by
choice.
