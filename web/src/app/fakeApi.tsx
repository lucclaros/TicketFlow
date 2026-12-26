import { fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { vi } from 'vitest'
import { App } from './App'

export type Account = { id: string; email: string; displayName: string; role: string }

export const user: Account = { id: '1', email: 'ana@example.test', displayName: 'Ana', role: 'Requester' }
export const other: Account = { id: '2', email: 'bea@example.test', displayName: 'Bea', role: 'SupportAgent' }

const json = (status: number, body?: unknown, account?: string) =>
  new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: account ? { 'X-TicketFlow-Account': account } : {},
  })

type DocumentsApi = (
  method: string,
  url: string,
  body?: Record<string, unknown>,
) => { status: number; body?: unknown }

type StoredTicket = {
  owner: Account
  number: number
  body: Record<string, unknown>
  version: number
  assignee: Account | null
  status: string
  history: Record<string, unknown>[]
  comments: Record<string, unknown>[]
  notes: Record<string, unknown>[]
}

const categories = [
  { id: 2, name: 'Software' },
  { id: 3, name: 'Network' },
]

const categoryOf = (ticket: StoredTicket) =>
  categories.find((category) => category.id === ticket.body.categoryId) ?? categories[0]

const isStaff = (account: Account) => account.role !== 'Requester'

/** The same transition table the server applies. */
function transitionsFor(actor: Account, { assignee, owner, status }: StoredTicket) {
  const admin = actor.role === 'Administrator'
  const works = admin || (isStaff(actor) && assignee?.id === actor.id)
  const asked = status === 'Resolved' && actor.id === owner.id
  if (!works && !asked) return []

  const targets: Record<string, string[]> = {
    Open: [...(assignee ? ['InProgress'] : []), ...(admin ? ['Closed'] : [])],
    InProgress: ['WaitingForRequester', 'Resolved'],
    WaitingForRequester: ['InProgress', 'Resolved'],
    Resolved: ['InProgress', 'Closed'],
    Closed: [],
  }
  return targets[status].map((to) => ({
    status: to,
    requiresComment:
      to === 'Resolved' ||
      (status === 'Resolved' && to === 'InProgress') ||
      (status === 'Open' && to === 'Closed'),
  }))
}

/** The same assignment rules the server applies, for the state these tests need. */
function actionsFor(actor: Account, ticket: StoredTicket) {
  const { assignee } = ticket
  const mine = assignee?.id === actor.id
  const admin = actor.role === 'Administrator'
  const manages = admin || (isStaff(actor) && (!assignee || mine))
  return {
    take: isStaff(actor) && !assignee,
    assign: admin || (isStaff(actor) && mine),
    unassign: !!assignee && (admin || mine),
    classify: manages,
    transitions: transitionsFor(actor, ticket),
    comment:
      ticket.status !== 'Closed' &&
      (actor.id === ticket.owner.id || actor.role === 'Administrator' || assignee?.id === actor.id),
  }
}

function event(
  eventType: string,
  actor: Account,
  oldValue: unknown,
  newValue: unknown,
  comment: unknown = null,
) {
  return {
    id: crypto.randomUUID(),
    eventType,
    actorName: actor.displayName,
    oldValue,
    newValue,
    commentId: comment ? crypto.randomUUID() : null,
    comment,
    occurredAt: '2026-03-01T12:00:00Z',
  }
}

function summary({ owner, number, body, assignee, status }: StoredTicket) {
  return {
    id: `ticket-${number}`,
    number,
    title: body.title,
    status,
    priority: body.priority,
    categoryName: categories.find((category) => category.id === body.categoryId)?.name,
    assigneeName: assignee?.displayName ?? null,
    requesterName: owner.displayName,
    createdAt: '2026-03-01T12:00:00Z',
    updatedAt: '2026-03-01T12:00:00Z',
  }
}

/** The filters of the list, applied as the server does. Order is not simulated. */
function matches(ticket: StoredTicket, params: URLSearchParams, userId: string) {
  const term = params.get('search')?.toLowerCase()
  const assignment = params.get('assignment')
  return (
    (!term ||
      String(ticket.body.title).toLowerCase().includes(term) ||
      term.replace(/^#/, '') === String(ticket.number)) &&
    (!params.has('status') || ticket.status === params.get('status')) &&
    (!params.has('priority') || ticket.body.priority === params.get('priority')) &&
    (!params.has('categoryId') || ticket.body.categoryId === Number(params.get('categoryId'))) &&
    (assignment !== 'Mine' || ticket.assignee?.id === userId) &&
    (assignment !== 'Unassigned' || !ticket.assignee) &&
    // Time is not simulated: whatever is resolved counts as recent.
    (!params.has('resolved') || ticket.status === 'Resolved')
  )
}

/** The numbers of the dashboard, over the tickets the account can see. */
function summaryOf(tickets: StoredTicket[]) {
  const open = tickets.filter((ticket) => ticket.status === 'Open')
  return {
    open: open.length,
    unassigned: open.filter((ticket) => !ticket.assignee).length,
    inProgress: tickets.filter((ticket) => ticket.status === 'InProgress').length,
    resolvedLast7Days: tickets.filter((ticket) => ticket.status === 'Resolved').length,
    openByPriority: ['Urgent', 'High', 'Medium', 'Low'].map((priority) => ({
      priority,
      count: open.filter((ticket) => ticket.body.priority === priority).length,
    })),
  }
}

/** Answers a decision on a proposal: what it returns, or how it is refused. */
type Decide = (id: string, decision: string) => { status: number; body: unknown }

type Call = { url: string; method: string; token?: string; body?: Record<string, unknown> }

/**
 * A small in-memory stand-in for the API. Like the real one, each token is bound to the account that
 * requested it, so a write is rejected when the account has changed since then.
 */
export function fakeApi(
  options: { signedIn?: boolean; database?: string; switchAfterFirstRead?: Account
    staff?: Account[] } = {},
) {
  let current: Account | null = options.signedIn ? user : null
  let issued = 0
  let keys = 0
  let reads = 0
  let sessionAvailable = true
  let dataAvailable = true
  const tickets: StoredTicket[] = []
  // The states an answer run goes through, one per read: the last one stays.
  let answers: Record<string, unknown>[] = []
  // A ticket's runs, as their list shows them, newest first.
  let ticketRuns: Record<string, unknown>[] = []
  let runsStarted = 0
  let similar: { ready: boolean; items: unknown[] } = { ready: true, items: [] }
  let articleApi: DocumentsApi = () => ({ status: 200, body: { canPublish: false, document: null } })
  // The states that a ticket's GitHub issue goes through, one per read: the last one stays.
  let gitHubIssues: (Record<string, unknown> | null)[] = [null]
  // The same, for the notification of its last escalation.
  let notifications: (Record<string, unknown> | null)[] = [null]
  let announcement: Record<string, unknown> | null = null
  let refusal: { status: number; code?: string } | undefined
  let decide: Decide | undefined
  const add = (owner: Account, body: Record<string, unknown>) => {
    const ticket: StoredTicket = {
      owner,
      number: tickets.length + 1,
      body: { categoryId: 2, ...body },
      version: 1,
      assignee: null,
      status: 'Open',
      history: [event('Created', owner, null, 'Open')],
      comments: [],
      notes: [],
    }
    tickets.push(ticket)
    return ticket
  }
  const details = (ticket: StoredTicket) => ({
    ...summary(ticket),
    description: ticket.body.description,
    category: categoryOf(ticket),
    assigneeId: current && isStaff(current) ? (ticket.assignee?.id ?? null) : null,
    version: ticket.version,
    actions: actionsFor(current!, ticket),
  })
  const agents = () => [other, ...(options.staff ?? [])]

  const assign = (ticket: StoredTicket, actor: Account, id: unknown) => {
    const next = agents().find((agent) => agent.id === id) ?? null
    const previous = ticket.assignee?.displayName ?? null
    ticket.history.push(event('AssigneeChanged', actor, previous, next?.displayName ?? null))
    ticket.assignee = next
    ticket.version++
  }

  const say = (ticket: StoredTicket, actor: Account, body: unknown, id = crypto.randomUUID()) => {
    const comment = {
      id,
      authorName: actor.displayName,
      byRequester: actor.id === ticket.owner.id,
      body,
      createdAt: '2026-03-01T12:00:00Z',
    }
    ticket.comments.push(comment)
    ticket.version++
    return comment
  }

  const move = (ticket: StoredTicket, actor: Account, to: string, comment?: unknown) => {
    const entry = event('StatusChanged', actor, ticket.status, to, comment ?? null)
    ticket.history.push(entry)
    if (comment) say(ticket, actor, comment, entry.commentId!)
    ticket.status = to
    ticket.version++
  }

  /** The ticket endpoints, with the same order of checks and visibility rules as the API. */
  const ticketApi = (url: string, method: string, token?: string, body?: Record<string, unknown>) => {
    if (!current) return json(401)
    const account = current.id
    const respond = (status: number, content?: unknown) => json(status, content, account)
    if (method === 'PUT') {
      if (!isStaff(current)) return respond(403)
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      const [, , , id, action] = url.split('/')
      const target = tickets.find((candidate) => `ticket-${candidate.number}` === id)!
      if (body!.version !== target.version) return respond(409, { code: 'version_conflict' })
      if (action === 'assignee') {
        assign(target, current, body!.assigneeId)
      } else {
        target.body.categoryId = body!.categoryId
        target.body.priority = body!.priority
        target.version++
      }
      return respond(200, details(target))
    }
    if (method === 'POST' && url.endsWith('/status')) {
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      const id = url.split('/')[3]
      const target = tickets.find((candidate) => `ticket-${candidate.number}` === id)!
      if (body!.version !== target.version) return respond(409, { code: 'version_conflict' })
      if (!transitionsFor(current, target).some((t) => t.status === body!.status)) {
        return respond(409, { code: 'invalid_state' })
      }
      move(target, current, body!.status as string, body!.comment)
      return respond(200, details(target))
    }
    if (url.endsWith('/internal-notes')) {
      if (!isStaff(current)) return respond(403)
      const target = tickets.find((candidate) => `ticket-${candidate.number}` === url.split('/')[3])!
      if (method === 'GET') return dataAvailable ? respond(200, target.notes) : respond(500)
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      if (refusal) return respond(refusal.status, { code: refusal.code })
      const note = {
        id: crypto.randomUUID(),
        authorName: current.displayName,
        body: body!.body,
        createdAt: '2026-03-01T12:30:00Z',
      }
      target.notes.push(note)
      return respond(201, note)
    }
    if (url.endsWith('/github-issue')) {
      if (!isStaff(current)) return respond(403)
      if (!dataAvailable) return respond(500)
      return respond(200, {
        issue: gitHubIssues.length > 1 ? gitHubIssues.shift() : gitHubIssues[0],
      })
    }
    if (url.endsWith('/escalation-notification')) {
      if (!isStaff(current)) return respond(403)
      if (!dataAvailable) return respond(500)
      return respond(200, {
        notification: notifications.length > 1 ? notifications.shift() : notifications[0],
        next: announcement,
      })
    }
    if (/\/article(\/draft)?$/.test(url)) {
      if (!isStaff(current)) return respond(403)
      if (method !== 'GET' && !token?.startsWith(`${owner()}:`)) {
        return respond(400, { code: 'antiforgery_failed' })
      }
      const answer = articleApi(method, url, body)
      return respond(answer.status, answer.body)
    }
    if (method === 'POST' && url.endsWith('/comments')) {
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      const id = url.split('/')[3]
      const target = tickets.find((candidate) => `ticket-${candidate.number}` === id)!
      if (body!.version !== target.version) return respond(409, { code: 'version_conflict' })
      if (!actionsFor(current, target).comment) return respond(409, { code: 'invalid_state' })
      const comment = say(target, current, body!.body)
      if (target.status === 'WaitingForRequester' && current.id === target.owner.id) {
        const entry = event('StatusChanged', current, target.status, 'InProgress', body!.body)
        target.history.push({ ...entry, commentId: comment.id })
        target.status = 'InProgress'
      }
      return respond(201, { comment, ticket: details(target) })
    }
    if (method === 'POST') {
      if (current.role !== 'Requester') return respond(403)
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      return respond(201, details(add(current, body!)))
    }
    if (!dataAvailable) return respond(500)
    if (url === '/api/categories') return respond(200, categories)
    if (url === '/api/agents') return respond(200, agents())

    const staff = current.role !== 'Requester'
    const visible = tickets.filter((ticket) => staff || ticket.owner.id === account)
    const [path, query] = url.split('?')
    if (path === '/api/dashboard/summary') return respond(200, summaryOf(visible))
    if (path === '/api/tickets') {
      const params = new URLSearchParams(query)
      const page = Number(params.get('page'))
      const found = visible.filter((ticket) => matches(ticket, params, account))
      const items = found.slice((page - 1) * 20, page * 20).map(summary)
      return respond(200, { items, page, pageSize: 20, totalCount: found.length })
    }
    const [, , , id, child] = path.split('/')
    const ticket = visible.find((candidate) => `ticket-${candidate.number}` === id)
    if (!ticket) return respond(404, { title: 'Ticket not found.', code: 'ticket_not_found' })
    if (child === 'similar') return staff ? respond(200, similar) : respond(403)
    if (child === 'comments') return respond(200, ticket.comments)
    if (child !== 'history') return respond(200, details(ticket))
    return respond(200, ticket.history)
  }
  const calls: Call[] = []
  const noRuns = { unfinished: 0, succeeded: 0, failed: 0, p50Ms: null, p95Ms: null }
  let documentsApi: DocumentsApi | undefined
  let tokensApi: DocumentsApi | undefined
  let metrics: Record<string, unknown> = {
    since: '2026-02-01T12:00:00Z',
    kinds: ['Analyze', 'Answer', 'Triage'].map((kind) => ({ kind, ...noRuns })),
    abstained: 0,
    proposals: { pending: 0, executed: 0, rejected: 0, stale: 0, expired: 0 },
    models: [],
    simulatedRuns: 0,
  }
  const owner = () => `${keys}:${current?.id ?? 'anonymous'}`

  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    const headers = init?.headers as Record<string, string> | undefined
    const sent = init?.body
    const body =
      sent instanceof FormData
        ? Object.fromEntries(sent)
        : sent
          ? (JSON.parse(sent as string) as Record<string, unknown>)
          : undefined
    const token = headers?.['X-XSRF-TOKEN']
    calls.push({ url, method, token, body })

    if (url === '/api/auth/antiforgery' || url === '/api/auth/me') {
      if (!sessionAvailable) return json(500)
      const response =
        url === '/api/auth/me'
          ? current
            ? json(200, current)
            : json(401)
          : json(200, { token: `${owner()}:${++issued}`, user: current })
      // Another tab acting right after the page learned who is signed in.
      if (++reads === 1 && options.switchAfterFirstRead) current = options.switchAfterFirstRead
      return response
    }
    if (url === '/api/health') {
      const database = options.database ?? 'Reachable'
      return json(database === 'Reachable' ? 200 : 503, { database })
    }
    if (url === '/api/kb/answers' || url.startsWith('/api/ai/runs/') || url.endsWith('/ai/runs')) {
      if (!current) return json(401)
      const respond = (status: number, content?: unknown) => json(status, content, current!.id)
      if (!isStaff(current)) return respond(403)
      if (method === 'GET') {
        if (!dataAvailable) return respond(500)
        if (url.endsWith('/ai/runs')) return respond(200, ticketRuns)
        return respond(200, answers.length > 1 ? answers.shift() : answers[0])
      }
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      if (refusal) return respond(refusal.status, { code: refusal.code })
      return respond(202, { id: `run-${++runsStarted}`, status: 'Queued' })
    }
    if (url.startsWith('/api/kb/documents')) {
      if (!current) return json(401)
      const respond = (status: number, content?: unknown) => json(status, content, current!.id)
      if (!isStaff(current)) return respond(403)
      if (method !== 'GET') {
        if (current.role !== 'Administrator') return respond(403)
        if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      } else if (!dataAvailable) return respond(500)
      const answer = documentsApi!(method, url, body)
      return respond(answer.status, answer.body)
    }
    if (url.startsWith('/api/access-tokens')) {
      if (!current) return json(401)
      const respond = (status: number, content?: unknown) => json(status, content, current!.id)
      if (!isStaff(current)) return respond(403)
      if (method !== 'GET' && !token?.startsWith(`${owner()}:`)) {
        return respond(400, { code: 'antiforgery_failed' })
      }
      if (!dataAvailable) return respond(500)
      const answer = tokensApi!(method, url, body)
      return respond(answer.status, answer.body)
    }
    if (url === '/api/ai/metrics') {
      if (!current) return json(401)
      if (!isStaff(current)) return json(403, undefined, current.id)
      return dataAvailable ? json(200, metrics, current.id) : json(500, undefined, current.id)
    }
    if (url.startsWith('/api/ai/proposals/')) {
      if (!current) return json(401)
      if (!token?.startsWith(`${owner()}:`)) return json(400, { code: 'antiforgery_failed' }, current.id)
      const [, , , , id, decision] = url.split('/')
      const answer = decide!(id, decision)
      return json(answer.status, answer.body, current.id)
    }
    if (/^\/api\/(tickets|categories|agents|dashboard)/.test(url)) {
      return ticketApi(url, method, token, body)
    }
    if (!token?.startsWith(`${owner()}:`)) return json(400, { code: 'antiforgery_failed' })
    if (url === '/api/auth/register') return json(201)
    if (url === '/api/auth/login') {
      if (body?.password !== 'right password') return json(401, { title: 'Invalid email or password.', code: 'invalid_credentials' })
      current = user
      return json(200, user)
    }
    current = null
    return json(204)
  })

  return {
    calls,
    writes: () => calls.filter((call) => call.method !== 'GET'),
    /** What a colleague does to the ticket while this page shows it. */
    assignAsSomeoneElse: (ticket: StoredTicket, to: Account) => assign(ticket, to, to.id),
    /** Puts the ticket where a test needs it, as if a colleague had done it. */
    move,
    say,
    /** What another tab does: it shares the cookies, so the account changes under this page. */
    switchAccount: (next: Account | null) => {
      current = next
    },
    account: () => current,
    tickets,
    addTicket: add,
    /** What reading the next question's run returns, in order. */
    setAnswers: (...runs: Record<string, unknown>[]) => {
      answers = runs
    },
    setTicketRuns: (...runs: Record<string, unknown>[]) => {
      ticketRuns = runs.map((run) => ({
        requestedByName: 'Bea',
        createdAt: '2026-03-01T13:00:00Z',
        ticketId: 'ticket-1',
        ticketNumber: 1,
        question: null,
        ...run,
      }))
    },
    /** Answers the requests about documents that pass the checks of the session and the role. */
    onDocuments: (answer: DocumentsApi) => {
      documentsApi = answer
    },
    /** Answers the requests about access tokens that pass the checks of the session and the role. */
    onAccessTokens: (answer: DocumentsApi) => {
      tokensApi = answer
    },
    setGitHubIssues: (...values: typeof gitHubIssues) => {
      gitHubIssues = values
    },
    setNotifications: (...values: typeof notifications) => {
      notifications = values
    },
    /** Turns the notifications of escalations on. */
    setAnnouncement: (value: typeof announcement) => {
      announcement = value
    },
    /** Answers the requests about a ticket's article. Without this, the ticket cannot be published. */
    onArticle: (answer: DocumentsApi) => {
      articleApi = answer
    },
    /** Replaces some of the numbers of the AI, which are zeros. */
    setMetrics: (values: Record<string, unknown>) => {
      metrics = { ...metrics, ...values }
    },
    setSimilar: (value: typeof similar) => {
      similar = value
    },
    onDecision: (answer: Decide) => {
      decide = answer
    },
    /** The ticket as the API shows it to the account on screen. */
    details,
    /** Refuses to start any run, and to save any internal note. */
    refuseQuestions: (status: number, code?: string) => {
      refusal = { status, code }
    },
    setDataAvailable: (available: boolean) => {
      dataAvailable = available
    },
    /** Makes the session impossible to read, as when the server stops responding. */
    setSessionAvailable: (available: boolean) => {
      sessionAvailable = available
    },
    /** Makes every token issued so far invalid, as when the server loses its keys. */
    expireTokens: () => {
      keys++
    },
  }
}

export const renderAt = (path: string) =>
  render(
    <MemoryRouter initialEntries={[path]}>
      <App />
    </MemoryRouter>,
  )

export const type = (label: string, value: string) =>
  fireEvent.change(screen.getByLabelText(label), { target: { value } })

export const click = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))
