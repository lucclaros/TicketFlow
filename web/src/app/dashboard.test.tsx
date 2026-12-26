import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user, type Account } from './fakeApi'

const requesterBea: Account = { ...other, role: 'Requester' }
const ticket = { title: 'Printer on fire', description: 'Smoke everywhere.', priority: 'High' }

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const card = (name: string) => screen.findByRole('link', { name })
const rows = () =>
  within(screen.getByRole('table', { name: 'Open tickets by priority' }))
    .getAllByRole('row')
    .slice(1)
    .map((row) => row.textContent)
const applied = () =>
  within(screen.getByRole('list', { name: 'Applied filters' }))
    .getAllByRole('listitem')
    .map((item) => item.textContent)

describe('dashboard', () => {
  it('shows zeros as numbers when there are no tickets', async () => {
    fakeApi({ signedIn: true })

    renderAt('/')

    expect(await card('Open: 0')).toBeDefined()
    for (const name of ['Unassigned: 0', 'In progress: 0', 'Resolved in the last 7 days: 0']) {
      expect(screen.getByRole('link', { name })).toBeDefined()
    }
    expect(rows()).toEqual(['Urgent0', 'High0', 'Medium0', 'Low0'])
    expect(screen.getByText('There are no open tickets right now.')).toBeDefined()
  })

  it('counts only what a requester can see', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    api.addTicket(requesterBea, ticket)

    renderAt('/')

    expect(await card('Open: 1')).toBeDefined()
    expect(rows()).toEqual(['Urgent0', 'High1', 'Medium0', 'Low0'])
    expect(screen.getByRole('heading', { name: 'Your tickets' })).toBeDefined()
  })

  it.each([
    ['Open: 2', ['Status: Open']],
    ['Unassigned: 1', ['Status: Open', 'Unassigned']],
    ['In progress: 1', ['Status: In progress']],
    ['Resolved in the last 7 days: 1', ['Resolved in the last 7 days']],
  ])('leads from the card "%s" to its list', async (name, filters) => {
    const api = fakeApi({ signedIn: true })
    for (let i = 0; i < 4; i++) api.addTicket(user, ticket)
    api.assignAsSomeoneElse(api.tickets[1], other)
    api.move(api.tickets[2], other, 'InProgress')
    api.move(api.tickets[3], other, 'Resolved', 'Fixed.')
    renderAt('/')

    fireEvent.click(await card(name))

    const total = Number(name.split(': ')[1])
    await screen.findByText(`${total} ${total === 1 ? 'ticket' : 'tickets'} · Page 1 of 1`)
    expect(applied()).toEqual(filters)
    // The link that was activated is gone: the keyboard continues from the new page.
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('main')))

    fireEvent.click(screen.getByRole('link', { name: 'Clear filters' }))
    expect(await screen.findByText('4 tickets · Page 1 of 1')).toBeDefined()
  })

  it('takes support staff to the unassigned queue', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    api.switchAccount(other)
    renderAt('/')
    expect(await screen.findByRole('heading', { name: 'All tickets' })).toBeDefined()

    fireEvent.click(await card('Unassigned: 1'))

    expect(await screen.findByRole('heading', { name: 'Unassigned tickets' })).toBeDefined()
    expect(screen.getByRole('link', { name: 'Unassigned' }).getAttribute('aria-current')).toBe('page')
  })

  it('recovers after an error', async () => {
    const api = fakeApi({ signedIn: true })
    api.setDataAvailable(false)
    renderAt('/')
    expect((await screen.findByRole('alert')).textContent).toContain('dashboard could not be loaded')

    api.setDataAvailable(true)
    click('Try again')

    expect(await card('Open: 0')).toBeDefined()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('discards the numbers of the previous account', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    api.addTicket(user, ticket)
    renderAt('/tickets/new')
    await screen.findByLabelText('Title')
    fireEvent.click(screen.getAllByRole('link', { name: 'Dashboard' })[0])
    await card('Open: 2')

    // Another tab signs in; leaving and coming back asks again.
    fireEvent.click(screen.getAllByRole('link', { name: 'New ticket' })[0])
    await screen.findByLabelText('Title')
    api.switchAccount(requesterBea)
    fireEvent.click(screen.getAllByRole('link', { name: 'Dashboard' })[0])

    expect(await card('Open: 0')).toBeDefined()
    expect(screen.queryByRole('link', { name: 'Open: 2' })).toBeNull()
    expect(screen.getByText('Welcome, Bea.', { exact: false })).toBeDefined()
  })
})

describe('list filters', () => {
  it('are named while their controls are folded away', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    renderAt('/tickets?search=printer&priority=High&categoryId=2&sort=Number&direction=Asc')
    await screen.findByText('1 ticket · Page 1 of 1')

    const toggle = screen.getByRole('button', { name: 'Filters (3)' })
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
    const panel = document.getElementById('ticket-filters')!
    expect(panel.className).toContain('hidden')
    await waitFor(() =>
      expect(applied()).toEqual([
        'Search: “printer”',
        'Priority: High',
        'Category: Software',
        'Order: number, ascending',
      ]),
    )

    fireEvent.click(toggle)
    expect(toggle.getAttribute('aria-expanded')).toBe('true')
    expect(panel.className).not.toContain('hidden')

    type('Status', 'Open')
    click('Apply')
    expect(await screen.findByRole('button', { name: 'Filters (4)' })).toBeDefined()
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
  })
})
