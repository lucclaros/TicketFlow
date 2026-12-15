import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { App } from './App'
import { click, fakeApi, other, type, user, type Account } from './fakeApi'

const requesterBea: Account = { ...other, role: 'Requester' }
const ticket = { description: 'Smoke everywhere.', priority: 'High' }

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/** Like renderAt, but the test can read the address and go back and forward. */
function open(path: string) {
  const router = createMemoryRouter([{ path: '*', element: <App /> }], { initialEntries: [path] })
  render(<RouterProvider router={router} />)
  return {
    address: () => router.state.location.pathname + router.state.location.search,
    go: (delta: number) => act(() => router.navigate(delta)),
  }
}

const value = (label: string) =>
  screen.getByLabelText<HTMLInputElement | HTMLSelectElement>(label).value
const titles = () =>
  screen.queryAllByRole('link', { name: /^#\d+ / }).map((link) => link.textContent)
const listCalls = (api: ReturnType<typeof fakeApi>) =>
  api.calls.filter((call) => call.url.startsWith('/api/tickets?')).map((call) => call.url)
const follow = (name: string) => fireEvent.click(screen.getByRole('link', { name }))

function many(api: ReturnType<typeof fakeApi>, count: number, title = 'Ticket') {
  for (let i = 1; i <= count; i++) api.addTicket(user, { ...ticket, title: `${title} ${i}` })
}

describe('ticket list', () => {
  it('restores a shared link with search, filters, order and page', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 25, 'Printer')

    open(
      '/tickets?search=printer&status=Open&priority=High&categoryId=2&sort=Priority&direction=Asc&page=2',
    )

    expect(await screen.findByText('25 tickets · Page 2 of 2')).toBeDefined()
    expect(value('Search by number or title')).toBe('printer')
    expect(value('Status')).toBe('Open')
    expect(value('Priority')).toBe('High')
    await waitFor(() => expect(value('Category')).toBe('2'))
    expect(value('Sort by')).toBe('Priority')
    expect(value('Order')).toBe('Asc')
    expect(listCalls(api)).toEqual([
      '/api/tickets?search=printer&status=Open&priority=High&categoryId=2&sort=Priority&direction=Asc&page=2&pageSize=20',
    ])
  })

  it('returns to the first page when the filters change, and follows Back', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 25)
    api.addTicket(user, { ...ticket, title: 'Broken chair', priority: 'Low' })
    const page = open('/tickets?page=2')
    await screen.findByText('26 tickets · Page 2 of 2')

    type('Priority', 'Low')
    // Nothing is searched until it is applied.
    expect(page.address()).toBe('/tickets?page=2')
    click('Apply')

    expect(await screen.findByText('1 ticket · Page 1 of 1')).toBeDefined()
    expect(page.address()).toBe('/tickets?priority=Low')
    expect(titles()).toEqual(['#26 Broken chair'])

    await page.go(-1)
    expect(await screen.findByText('26 tickets · Page 2 of 2')).toBeDefined()
    expect(value('Priority')).toBe('')

    await page.go(1)
    expect(await screen.findByText('1 ticket · Page 1 of 1')).toBeDefined()
    expect(value('Priority')).toBe('Low')
  })

  it.each([
    ['/tickets?priority=High&page=5', '21 tickets · Page 2 of 2', '/tickets?priority=High&page=2'],
    ['/tickets?search=nothing&page=3', 'No tickets match your search and filters.', '/tickets?search=nothing'],
  ])('moves a page past the end back into range: %s', async (from, shows, to) => {
    const api = fakeApi({ signedIn: true })
    many(api, 21)

    const linked = open(from)

    expect(await screen.findByText(shows)).toBeDefined()
    expect(linked.address()).toBe(to)
    expect(screen.queryByText('Page 5', { exact: false })).toBeNull()
  })

  it('leads back from a ticket to the same view', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 25)
    const page = open('/tickets?status=Open&page=2')

    fireEvent.click(await screen.findByRole('link', { name: '#21 Ticket 21' }))
    await screen.findByRole('heading', { name: '#21 Ticket 21' })
    follow('Back to tickets')

    expect(await screen.findByText('25 tickets · Page 2 of 2')).toBeDefined()
    expect(page.address()).toBe('/tickets?status=Open&page=2')
    expect(value('Status')).toBe('Open')
  })

  it('offers support staff the queue views and keeps the filters between them', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 2)
    api.assignAsSomeoneElse(api.tickets[0], other)
    api.switchAccount(other)
    const page = open('/tickets?priority=High')
    await screen.findByText('2 tickets · Page 1 of 1')

    follow('Mine')
    expect(await screen.findByRole('heading', { name: 'My tickets' })).toBeDefined()
    await screen.findByText('1 ticket · Page 1 of 1')
    expect(titles()).toEqual(['#1 Ticket 1'])
    expect(page.address()).toBe('/tickets?priority=High&assignment=Mine')
    expect(screen.getByRole('link', { name: 'Mine' }).getAttribute('aria-current')).toBe('page')

    follow('Unassigned')
    await screen.findByRole('link', { name: '#2 Ticket 2' })
    expect(titles()).toEqual(['#2 Ticket 2'])
  })

  it('tells an empty queue apart from a search without matches', async () => {
    const api = fakeApi({ signedIn: true })
    api.switchAccount(other)
    open('/tickets?assignment=Mine')
    expect(await screen.findByText('No tickets are assigned to you.')).toBeDefined()

    type('Search by number or title', 'printer')
    click('Apply')
    expect(await screen.findByText('No tickets match your search and filters.')).toBeDefined()

    follow('Clear filters')
    expect(await screen.findByText('No tickets are assigned to you.')).toBeDefined()
    expect(value('Search by number or title')).toBe('')
  })

  it('gives requesters no views and ignores one in the address', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 1)

    open('/tickets?assignment=Mine&status=Nonsense')

    await screen.findByText('1 ticket · Page 1 of 1')
    expect(screen.queryByRole('navigation', { name: 'Views' })).toBeNull()
    expect(listCalls(api)).toEqual(['/api/tickets?page=1&pageSize=20'])
  })

  it('does not let a late answer replace the current results', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, { ...ticket, title: 'Printer' })
    api.addTicket(user, { ...ticket, title: 'Monitor' })
    let release = () => {}
    const held = new Promise<void>((resolve) => (release = resolve))
    let answered = false
    const answer = window.fetch
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      if (!url.includes('search=printer')) return answer(url, init)
      await held
      const response = await answer(url, init)
      answered = true
      return response
    })
    open('/tickets')
    await screen.findByText('2 tickets · Page 1 of 1')

    type('Search by number or title', 'printer')
    click('Apply')
    type('Search by number or title', 'monitor')
    click('Apply')
    await screen.findByText('1 ticket · Page 1 of 1')

    await act(async () => {
      release()
      await waitFor(() => expect(answered).toBe(true))
    })
    expect(titles()).toEqual(['#2 Monitor'])
  })

  it('does not show results produced for another account', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, { ...ticket, title: 'Private to Ana' })
    api.addTicket(requesterBea, { ...ticket, title: 'Private to Bea' })
    open('/tickets')
    await screen.findByRole('link', { name: '#1 Private to Ana' })
    api.switchAccount(requesterBea)

    type('Search by number or title', 'private')
    click('Apply')

    await screen.findByRole('link', { name: '#2 Private to Bea' })
    expect(screen.getByRole('button', { name: /Account: ?Bea/ })).toBeDefined()
    expect(screen.queryByRole('link', { name: '#1 Private to Ana' })).toBeNull()
  })

  it('gives a new account its queue without the previous search', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, { ...ticket, title: 'Salary of Ana' })
    api.addTicket(requesterBea, { ...ticket, title: 'Chair of Bea' })
    const page = open('/tickets?search=salary&priority=High')
    await screen.findByRole('link', { name: '#1 Salary of Ana' })
    api.switchAccount(requesterBea)

    // This request is the one that finds out. Its answer is discarded.
    type('Sort by', 'Number')
    click('Apply')

    await screen.findByRole('link', { name: '#2 Chair of Bea' })
    expect(page.address()).toBe('/tickets')
    expect(value('Search by number or title')).toBe('')
    expect(value('Priority')).toBe('')
    const calls = listCalls(api)
    const detected = calls.findIndex((url) => url.includes('sort=Number'))
    expect(calls.slice(detected + 1)).toEqual(['/api/tickets?page=1&pageSize=20'])

    // The entry was replaced, so one step back is the one before it.
    await page.go(-1)
    expect(page.address()).toBe('/tickets?search=salary&priority=High')
  })

  it('forgets the way back to the previous queue when the account changes on a ticket', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, { ...ticket, title: 'Salary of Ana' })
    const page = open('/tickets?search=salary')
    fireEvent.click(await screen.findByRole('link', { name: '#1 Salary of Ana' }))
    await screen.findByLabelText('New comment')
    api.switchAccount(requesterBea)
    const before = listCalls(api).length

    type('New comment', 'Hello')
    click('Post comment')
    await screen.findByRole('button', { name: /Account: ?Bea/ })
    fireEvent.click(await screen.findByRole('link', { name: 'Back to tickets' }))

    await screen.findByText('You have not created any tickets yet.')
    expect(page.address()).toBe('/tickets')
    expect(listCalls(api).slice(before)).toEqual(['/api/tickets?page=1&pageSize=20'])
  })

  it('does not carry the search to whoever signs in after signing out', async () => {
    const api = fakeApi({ signedIn: true })
    api.switchAccount(requesterBea)
    const page = open('/tickets?search=salary')
    await screen.findByText('No tickets match your search and filters.')

    click(/Account: ?Bea/)
    click('Sign out')
    await screen.findByRole('heading', { name: 'Sign in' })
    type('Email', user.email)
    type('Password', 'right password')
    click('Sign in')

    await screen.findByText('You have not created any tickets yet.')
    expect(page.address()).toBe('/tickets')
  })

  it('keeps the view when the same account signs in again', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 1, 'Printer')
    const page = open('/tickets?search=printer')
    await screen.findByText('1 ticket · Page 1 of 1')
    api.switchAccount(null)

    click('Apply')
    type('Sort by', 'Number')
    click('Apply')
    await screen.findByRole('heading', { name: 'Sign in' })
    type('Email', user.email)
    type('Password', 'right password')
    click('Sign in')

    await screen.findByText('1 ticket · Page 1 of 1')
    expect(page.address()).toBe('/tickets?search=printer&sort=Number')
  })

  it('moves the focus to the new results after changing page', async () => {
    const api = fakeApi({ signedIn: true })
    many(api, 21)
    open('/tickets')
    await screen.findByText('21 tickets · Page 1 of 2')

    follow('Next')

    const count = await screen.findByText('21 tickets · Page 2 of 2')
    await waitFor(() => expect(document.activeElement).toBe(count))
  })
})
