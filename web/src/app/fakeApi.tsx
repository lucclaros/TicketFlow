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

type StoredTicket = { owner: Account; number: number; body: Record<string, unknown> }

const categories = [{ id: 2, name: 'Software' }]

function summary({ owner, number, body }: StoredTicket) {
  return {
    id: `ticket-${number}`,
    number,
    title: body.title,
    status: 'Open',
    priority: body.priority,
    categoryName: 'Software',
    requesterName: owner.displayName,
    createdAt: '2026-03-01T12:00:00Z',
  }
}

type Call = { url: string; method: string; token?: string; body?: Record<string, unknown> }

/**
 * A small in-memory stand-in for the API. Like the real one, each token is bound to the account that
 * requested it, so a write is rejected when the account has changed since then.
 */
export function fakeApi(
  options: { signedIn?: boolean; database?: string; switchAfterFirstRead?: Account } = {},
) {
  let current: Account | null = options.signedIn ? user : null
  let issued = 0
  let keys = 0
  let reads = 0
  let sessionAvailable = true
  let dataAvailable = true
  const tickets: StoredTicket[] = []
  const add = (owner: Account, body: Record<string, unknown>) => {
    const ticket = { owner, number: tickets.length + 1, body }
    tickets.push(ticket)
    return ticket
  }
  const details = (ticket: StoredTicket) => ({
    ...summary(ticket),
    description: ticket.body.description,
    category: categories[0],
    updatedAt: '2026-03-01T12:00:00Z',
  })

  /** The ticket endpoints, with the same order of checks and visibility rules as the API. */
  const ticketApi = (url: string, method: string, token?: string, body?: Record<string, unknown>) => {
    if (!current) return json(401)
    const account = current.id
    const respond = (status: number, content?: unknown) => json(status, content, account)
    if (method === 'POST') {
      if (current.role !== 'Requester') return respond(403)
      if (!token?.startsWith(`${owner()}:`)) return respond(400, { code: 'antiforgery_failed' })
      return respond(201, details(add(current, body!)))
    }
    if (!dataAvailable) return respond(500)
    if (url === '/api/categories') return respond(200, categories)

    const staff = current.role !== 'Requester'
    const visible = tickets.filter((ticket) => staff || ticket.owner.id === account)
    const [path, query] = url.split('?')
    if (path === '/api/tickets') {
      const page = Number(new URLSearchParams(query).get('page'))
      const items = visible.slice((page - 1) * 20, page * 20).map(summary)
      return respond(200, { items, page, pageSize: 20, totalCount: visible.length })
    }
    const [, , , id, child] = path.split('/')
    const ticket = visible.find((candidate) => `ticket-${candidate.number}` === id)
    if (!ticket) return respond(404, { title: 'Ticket not found.', code: 'ticket_not_found' })
    if (child !== 'history') return respond(200, details(ticket))
    const entry = {
      id: 'entry',
      eventType: 'Created',
      actorName: ticket.owner.displayName,
      occurredAt: '2026-03-01T12:00:00Z',
    }
    return respond(200, [entry])
  }
  const calls: Call[] = []
  const owner = () => `${keys}:${current?.id ?? 'anonymous'}`

  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    const headers = init?.headers as Record<string, string> | undefined
    const body = init?.body ? (JSON.parse(init.body as string) as Record<string, unknown>) : undefined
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
    if (url.startsWith('/api/tickets') || url === '/api/categories') {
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
    writes: () => calls.filter((call) => call.method === 'POST'),
    /** What another tab does: it shares the cookies, so the account changes under this page. */
    switchAccount: (next: Account | null) => {
      current = next
    },
    account: () => current,
    tickets,
    addTicket: add,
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
