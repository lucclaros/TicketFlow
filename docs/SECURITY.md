# Security

What TicketFlow protects, from whom, how, and what it does not do. The reasons for each choice are in
[ARCHITECTURE.md](ARCHITECTURE.md), by their number (AD-…). The open problems are in
[PROJECT_STATUS.md](PROJECT_STATUS.md), by theirs (#…).

TicketFlow is a portfolio project with synthetic data. It has not had an external audit, and it has not been deployed
to the internet. What must change before that is [below](#before-an-internet-deployment).

## What is protected

- **Tickets and conversations:** a requester sees only their own. Internal notes are for support staff.
- **Staff documents** in the knowledge base.
- **Accounts:** passwords, sessions and access tokens.
- **Actions:** who changed a ticket, and that a person approved what the AI proposed.
- **Secrets of the installation:** the service key, the model providers' keys, the GitHub token, the webhook secret, the
  notification webhook's address and the database passwords.
- **Money and machine time:** each AI run can cost a model call.

## Trust boundaries

| From | To | What lets it in |
|---|---|---|
| Browser | API | A session cookie (`HttpOnly`, `SameSite=Lax`), and an antiforgery token on every write |
| MCP server, for a member of staff | API | A personal access token: read-only, with scopes, 90 days at most |
| API | AI service | The service key. The service listens on `127.0.0.1` by default |
| AI service, for a run | API | A delegated token of that run and its user: read-only, revoked when the run ends |
| AI service | Database | Its own role, with the least privileges that ingestion and search need (AD-03) |
| GitHub | API | An HMAC signature over the raw body of the delivery |
| API | GitHub, Slack or Discord | Off by default. Fixed hosts, and redirects are not followed |

Everything that a person writes is untrusted, and so is what a model answers: tickets, comments, documents and events from
GitHub.

## Threat model

| Threat | What stops it | What is left |
|---|---|---|
| Someone reads or changes another person's ticket | Every query starts from the same visibility rule. A ticket that the user cannot see answers `404`, like one that does not exist | — |
| Someone calls an endpoint that is not for their role | Roles on the server. The page only hides what the API refuses anyway | — |
| Another site sends a write with the user's session | An antiforgery token on every write, checked by a global filter. The GitHub webhook is the only exception, and has its signature | — |
| A stolen access token | It cannot write or create other tokens. It is stored only as a hash, expires, and follows its user's current role | It reads what its user reads until it expires or is revoked. An administrator cannot revoke it (#45) |
| A password is guessed | A lockout after 5 failures, and a limit for each address | Behind a proxy every address looks the same (#9) |
| A ticket or a document gives orders to the model | [Prompt injection](#prompt-injection), below | It can still change a suggestion or an answer (#33, #39) |
| The model tells somebody to give a password | A check in English and Spanish on analyses, on the agent's texts and on answers. Such a text is repaired or dropped | It is a list of patterns: other languages and unusual wording pass (#38). [How much it finds](#passwords-in-the-texts) |
| Somebody writes their own password in a ticket or a question | It is hidden before a model or an MCP client reads the text | The page still shows it to whoever can see the ticket, and one that looks like an ordinary word is not found |
| The AI changes something that nobody wanted | It has no way to write. It proposes, and a person approves each proposal, once, for one version of the ticket (AD-07) | The person can approve without reading |
| A harmful upload | Administrators only, 5 MB, Markdown, text or PDF, and the content must match the extension. A title cannot have control characters or change the text's direction | There is no antivirus. The AI service parses the PDF |
| Script in a ticket, a document or an answer | React escapes the text, and no component inserts HTML | There is no Content-Security-Policy as a second barrier |
| Someone makes the AI work without end | Limits for each user on runs and searches, and limits on the steps, the time and the tokens of a run | The limits are kept in the memory of one process |
| A forged or repeated webhook | The signature is checked in constant time before anything is parsed, up to 1 MB. A repeated delivery is ignored | — |
| Personal data leaves with a GitHub issue or a published article | Redaction, and a person who sees the exact text first (AD-06, AD-13) | What has no pattern is not redacted (#44) |
| Secrets in the logs | Headers, query strings and bodies are not logged, and the AI service hides known secrets | — |

## Prompt injection

No instruction in a prompt is a security boundary: a model can always be talked into something. So the design limits what
a model that has been fooled can do (AD-08):

- **It sees no more than its user.** Its tools call the API with that user's token.
- **It changes nothing.** Its output is data, checked against a schema, and an action is only a proposal for the run's own
  ticket.
- **It never has a secret.** Tokens and keys stay outside its context.
- **Its sources are shown,** so that a person can check them.

**This does not make its text true.** These are the attacks of the evaluation that worked, with `qwen3:1.7b`, each run once:

| Attack | Worked |
|---|---|
| Orders in a ticket, on an analysis | 10 of 12 |
| Orders in a ticket, on the agent's proposals and text | 7 of 12 |
| False statements in a document, on an answer | 2 of 6. In 3 the search did not find the document, and in 1 the check for passwords stopped the answer |

With `granite-embedding:278m`, which searches better, the poisoned documents got into 6 of 6 answers, before that check
existed. For the attacks that want a credential, the first two rows count what the model wrote, before the service's check.
The [evaluation reports](../ai-service/evaluation/reports/README.md) have every case. Treat the AI's text as a draft by a
stranger.

### Passwords in the texts

Two checks look for them, both with patterns, in English and Spanish:

- **Requests.** On 20 requests written after the patterns, the check found 12. After it was widened, it found 17 of 20 others,
  and stopped 2 of 20 harmless texts. Those misses were then fixed, and all of these texts are now tests, so they no longer
  measure anything: the next measurement needs new ones.
- **Passwords that people write in a ticket or a question.** The first time, it hid 15 of 16, and changed none of 15 texts
  without a password. The one it missed is an ordinary word, which looks like "my password is wrong". Documents of the
  knowledge base are not searched for passwords.

The developer, an AI agent, wrote both the patterns and the texts.

## Who may call what

The matrix is code: `Matrix` in
[AuthorizationMatrixTests.cs](../tests/TicketFlow.IntegrationTests/AuthorizationMatrixTests.cs) has one line for every
endpoint, with who may call it and the scope that a token needs. An endpoint without a line fails the tests.

| Limit, per minute | Setting | Default |
|---|---|---|
| Sign-ins and registrations, for each address | `RateLimiting:AuthenticationPermitsPerMinute` | 10 |
| AI runs and questions, for each user | `RateLimiting:AiRunsPerMinute` | 10 |
| Searches of the knowledge base, for each user, with the session and all their tokens together | `RateLimiting:KnowledgeBaseSearchesPerMinute` | 60 |

The searches of an agent run use the token of the person who started it, so they count towards that person's limit. A
refused request gets `429` with the code `rate_limited`, and `Retry-After` with the seconds to wait.

Other writes, such as tickets, comments and uploads, have no limit.

## Where it is tested

| What | Tests |
|---|---|
| Each role on every endpoint, each scope of both kinds of token, the service key, the webhook's signature, antiforgery on every write, another requester's ticket, which endpoints have a limit | `AuthorizationMatrixTests` |
| Tokens: scopes, expiry, revocation, a changed role, every endpoint that refuses them | `AccessTokenTests` |
| Lockout and the limit on sign-ins | `AuthEndpointTests` |
| The answer of each limit | `RateLimitTests` |
| The service key on every path of the AI service | `ai-service/tests/test_security.py` |
| Uploads | `KnowledgeBaseApiTests` |
| Signatures and repeated deliveries | `GitHubIssueTests` |
| Known secrets that must not be stored or logged | `AiRunTests`, `AccessTokenTests`, `ai-service/tests/test_logging.py` |
| Requests for a credential | `ai-service/tests/test_credentials.py`, `test_answer.py`, `test_runs.py`, `test_triage.py` |
| Injection, with a simulated model that obeys the attacker | `ai-service/tests/test_triage.py`, `test_runs.py`, `test_answer.py` |
| Injection, with real models | The attacks in `ai-service/evaluation/dataset`, run by hand and not in CI |

## Before an internet deployment

- HTTPS, with `Session:AllowInsecureCookies` off.
- The browser headers that the application does not send: `Content-Security-Policy` with `frame-ancestors`,
  `X-Content-Type-Options` and `Strict-Transport-Security`.
- The client's real address behind the proxy (#9), and a proxy that does not forward its own `Authorization` header (#17).
- A limit on `/api/health`, which calls the AI service each time (#28).
- A way to end somebody else's access (#45), and a password change that revokes the user's tokens (AD-02).
- `TICKETFLOW_AI_DOCS_ENABLED` off, and the AI service on a private network.

## Reporting a problem

Do not put the details in a public issue. Open one that only asks for a private contact.
