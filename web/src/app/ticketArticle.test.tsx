import { cleanup, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user } from './fakeApi'

const ticket = { title: 'VPN is down', description: 'It fails.', priority: 'High' }
const document = { id: 'doc-1', title: 'VPN lease', status: 'Pending' }
const draft = {
  title: '[requester] has no VPN',
  body: '## Problem\n\nIt fails.\n\n## Resolution\n\nRenew it.\n',
  replaced: [
    { kind: 'Name', count: 2 },
    { kind: 'Email', count: 1 },
  ],
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

type Answer = { status: number; body?: unknown }

/** A resolved ticket that the agent on screen can publish, until `publish` succeeds. */
async function open(publish: (body: Record<string, unknown>) => Answer, asStaff = true) {
  const api = fakeApi({ signedIn: true })
  const stored = api.addTicket(user, ticket)
  stored.status = 'Resolved'
  stored.assignee = other
  let article: object = { canPublish: true, document: null }
  api.onArticle((method, url, body) => {
    if (method === 'GET') return { status: 200, body: url.endsWith('/draft') ? draft : article }
    const answer = publish(body!)
    if (answer.status === 201) article = answer.body as object
    return answer
  })
  if (asStaff) api.switchAccount(other)
  renderAt('/tickets/ticket-1')
  await screen.findByRole('heading', { name: 'Timeline' })
  return { api, stored, setArticle: (value: object) => (article = value) }
}

const created = { status: 201, body: { canPublish: false, document } }
const text = () => screen.getByLabelText('Article text') as HTMLTextAreaElement

async function prepare() {
  await screen.findByRole('button', { name: 'Prepare an article' })
  click('Prepare an article')
  await screen.findByLabelText('Article text')
}

describe('publishing a ticket', () => {
  it('shows the draft to edit, says that the check can miss things, and publishes what the person wrote', async () => {
    const { api } = await open(() => created)
    await prepare()

    expect(screen.getByText(/the automatic check can miss things/)).toBeDefined()
    expect(screen.getByText(/It replaced 2 names, 1 email address\./)).toBeDefined()
    expect(screen.getByText(/Internal notes are not in it/)).toBeDefined()
    expect(text().value).toBe(draft.body)
    // Nothing is stored by looking.
    expect(api.writes()).toEqual([])

    type('Article title', 'VPN lease')
    type('Article text', 'Renew the lease.')
    click('Publish for support staff')
    // A double click sends it once.
    click(/Working|Publish/)

    const link = await screen.findByRole('link', { name: 'VPN lease' })
    expect(link.getAttribute('href')).toBe('/knowledge/documents/doc-1')
    // The focus moves in an effect, which can run just after the text appears.
    await waitFor(() =>
      expect(screen.getByText('Article published.')).toBe(window.document.activeElement),
    )
    expect(screen.queryByLabelText('Article text')).toBeNull()
    expect(api.writes()).toMatchObject([
      { url: '/api/tickets/ticket-1/article', body: { title: 'VPN lease', body: 'Renew the lease.' } },
    ])
  })

  it('names what the server still found, and keeps the text to correct it', async () => {
    let attempts = 0
    await open(() =>
      ++attempts > 1
        ? created
        : {
            status: 400,
            body: {
              code: 'kb_article_not_redacted',
              findings: [
                { kind: 'Email', text: 'it@example.test' },
                { kind: 'Password', text: 'Verano2024' },
              ],
            },
          },
    )
    await prepare()
    type('Article text', 'Write to it@example.test')
    click('Publish for support staff')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Nothing was published.')
    expect(alert.textContent).toContain('email address: it@example.test')
    expect(alert.textContent).toContain('password: Verano2024')
    await waitFor(() => expect(alert).toBe(window.document.activeElement))
    expect(text().value).toBe('Write to it@example.test')

    type('Article text', 'Write to support.')
    click('Publish for support staff')
    expect(await screen.findByText('Article published.')).toBeDefined()
  })

  it('does not send an empty text, and discards the draft', async () => {
    const { api } = await open(() => created)
    await prepare()
    type('Article text', '  ')
    click('Publish for support staff')

    expect(screen.getByText('Write something first.')).toBeDefined()
    click('Discard')
    expect(screen.queryByLabelText('Article text')).toBeNull()
    expect(screen.getByRole('button', { name: 'Prepare an article' })).toBeDefined()
    expect(api.writes()).toEqual([])
  })

  it('shows the article that a colleague published meanwhile', async () => {
    const { setArticle } = await open(() => {
      setArticle({ canPublish: false, document })
      return { status: 409, body: { code: 'kb_ticket_published' } }
    })
    await prepare()
    click('Publish for support staff')

    expect(await screen.findByRole('link', { name: 'VPN lease' })).toBeDefined()
    expect(screen.queryByText('Article published.')).toBeNull()
  })

  it('appears once the ticket is resolved', async () => {
    const { stored, setArticle } = await open(() => created)
    cleanup()
    stored.status = 'InProgress'
    setArticle({ canPublish: false, document: null })
    renderAt('/tickets/ticket-1')
    await screen.findByRole('heading', { name: 'Timeline' })
    expect(screen.queryByRole('heading', { name: 'Knowledge base article' })).toBeNull()

    setArticle({ canPublish: true, document: null })
    click('Resolve')
    type('Resolution comment', 'Renewed.')
    click(/^Confirm/)
    expect(await screen.findByRole('button', { name: 'Prepare an article' })).toBeDefined()
  })

  it('is not there for requesters, who do not even ask for it', async () => {
    const { api } = await open(() => created, false)
    await waitFor(() => expect(screen.getByText('It fails.')).toBeDefined())

    expect(screen.queryByRole('heading', { name: 'Knowledge base article' })).toBeNull()
    expect(api.calls.filter((call) => call.url.includes('/article'))).toEqual([])
  })
})
