import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user, type Account } from './fakeApi'

const requesterBea: Account = { ...other, role: 'Requester' }

const ticket = { title: 'Printer on fire', description: 'Smoke everywhere.', priority: 'High' }

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const follow = (name: string) => fireEvent.click(screen.getAllByRole('link', { name })[0])

const value = (label: string) => screen.getByLabelText<HTMLInputElement>(label).value

async function fillForm() {
  await screen.findByLabelText('Title')
  type('Title', `  ${ticket.title} `)
  type('Category', '2')
  type('Priority', ticket.priority)
  type('Description', ticket.description)
}

describe('tickets', () => {
  it('creates a ticket, then shows it with its history and in the list', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/tickets')
    await screen.findByText('You have not created any tickets yet.')

    follow('New ticket')
    await fillForm()
    click('Create ticket')

    expect(await screen.findByText('Ticket #1 created.')).toBeDefined()
    const heading = screen.getByRole('heading', { name: '#1 Printer on fire' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(await screen.findByText('Created by Ana', { exact: false })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
    expect(api.writes()[0].body).toEqual({ ...ticket, categoryId: 2 })
    expect(api.writes()[0].token).toContain(`:${user.id}:`)

    follow('Back to tickets')
    expect(await screen.findByRole('link', { name: '#1 Printer on fire' })).toBeDefined()
  })

  it('validates the form before calling the API', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/tickets/new')
    await screen.findByLabelText('Title')
    type('Title', '   ')
    type('Description', 'x'.repeat(4001))

    click('Create ticket')

    for (const label of ['Title', 'Category', 'Description']) {
      expect(screen.getByLabelText(label).getAttribute('aria-invalid')).toBe('true')
    }
    expect(document.activeElement).toBe(screen.getByLabelText('Title'))
    expect(api.writes()).toEqual([])
  })

  it('offers a retry when the tickets cannot be loaded', async () => {
    const api = fakeApi({ signedIn: true })
    api.setDataAvailable(false)
    renderAt('/tickets')
    expect((await screen.findByRole('alert')).textContent).toContain('could not be loaded')

    api.setDataAvailable(true)
    click('Try again')

    expect(await screen.findByText('You have not created any tickets yet.')).toBeDefined()
  })

  it('pages through the list', async () => {
    const api = fakeApi({ signedIn: true })
    for (let i = 1; i <= 21; i++) api.addTicket(user, { ...ticket, title: `Ticket ${i}` })
    renderAt('/tickets')
    await screen.findByText('21 tickets · Page 1 of 2')

    follow('Next')

    expect(await screen.findByRole('link', { name: '#21 Ticket 21' })).toBeDefined()
    expect(screen.queryByRole('link', { name: '#1 Ticket 1' })).toBeNull()
  })

  it('lets support staff read every ticket but not create one', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(requesterBea, ticket)
    api.switchAccount(other)
    renderAt('/tickets/new')

    expect(await screen.findByRole('heading', { name: 'All tickets' })).toBeDefined()
    expect(screen.queryByRole('link', { name: 'New ticket' })).toBeNull()
    fireEvent.click(await screen.findByRole('link', { name: '#1 Printer on fire' }))
    expect(await screen.findByText('Smoke everywhere.')).toBeDefined()
  })

  it('keeps the draft and waits for the user when the token is rejected', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/tickets/new')
    await fillForm()
    api.expireTokens()

    click('Create ticket')

    expect((await screen.findByRole('alert')).textContent).toContain('You are still signed in as Ana')
    expect(value('Description')).toBe(ticket.description)
    expect(api.writes()).toHaveLength(1)
    expect(api.tickets).toHaveLength(0)

    click('Create ticket')
    expect(await screen.findByText('Ticket #1 created.')).toBeDefined()
    expect(api.writes()).toHaveLength(2)
    expect(api.tickets).toHaveLength(1)
  })

  it.each([
    ['another requester', requesterBea],
    ['an agent', other],
  ])('discards the draft when %s took over before sending', async (_, next) => {
    const api = fakeApi({ signedIn: true })
    renderAt('/tickets/new')
    await fillForm()
    api.switchAccount(next)

    click('Create ticket')

    expect((await screen.findByRole('alert')).textContent).toContain('You are now signed in as Bea')
    expect(screen.queryByDisplayValue(ticket.description)).toBeNull()
    expect(api.writes()).toHaveLength(1)
    expect(api.tickets).toHaveLength(0)
  })

  it('does not show data of another account under the name on screen', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(requesterBea, { ...ticket, title: 'Private to Bea' })
    renderAt('/')
    await screen.findByRole('heading', { name: 'Welcome, Ana' })
    api.switchAccount(requesterBea)

    follow('Tickets')

    // By the time Bea's ticket appears, the page says it is Bea.
    await screen.findByRole('link', { name: '#1 Private to Bea' })
    expect(screen.getByRole('button', { name: /Account: ?Bea/  })).toBeDefined()
    expect(screen.getByRole('alert').textContent).toContain('You are now signed in as Bea')
  })

  it('removes private data when the session has ended', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    renderAt('/tickets')
    await screen.findByRole('link', { name: '#1 Printer on fire' })
    api.switchAccount(null)

    follow('#1 Printer on fire')

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
    await waitFor(() => expect(screen.queryByText(ticket.title, { exact: false })).toBeNull())
  })

  it('reports a ticket of someone else as not found', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(requesterBea, ticket)

    renderAt('/tickets/ticket-1')

    expect(await screen.findByRole('heading', { name: 'Ticket not found' })).toBeDefined()
    expect(screen.queryByText(ticket.description)).toBeNull()
  })
})
