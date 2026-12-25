import { cleanup, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, user } from './fakeApi'

const ticket = { title: 'VPN drops', description: 'Every ten minutes.', priority: 'High' }
const item = {
  id: 'ticket-2',
  number: 2,
  title: 'VPN <b>drops</b> too',
  status: 'Resolved',
  categoryName: 'Network',
  similarity: 0.9,
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function start(account = other) {
  const api = fakeApi({ signedIn: true })
  api.addTicket(user, ticket)
  api.addTicket(user, { ...ticket, title: 'VPN <b>drops</b> too' })
  api.switchAccount(account)
  return api
}

const panel = async () => within(await screen.findByRole('region', { name: 'Similar tickets' }))

describe('Similar tickets', () => {
  it('lists them for staff, and opens one', async () => {
    start().setSimilar({ ready: true, items: [item] })
    renderAt('/tickets/ticket-1')

    const link = await (await panel()).findByRole('link', { name: '#2 VPN <b>drops</b> too' })
    expect((await panel()).getByText('Resolved')).toBeDefined()
    expect((await panel()).getByText('Network')).toBeDefined()

    link.click()
    expect(await screen.findByRole('heading', { name: '#2 VPN <b>drops</b> too' })).toBeDefined()
  })

  it.each([
    [{ ready: true, items: [] }, 'No other ticket is similar enough.'],
    [{ ready: false, items: [] }, 'This ticket has not been compared with the others yet.'],
  ])('says when there is nothing to show', async (value, text) => {
    start().setSimilar(value)
    renderAt('/tickets/ticket-1')

    expect(await (await panel()).findByText(text)).toBeDefined()
  })

  it('can be loaded again', async () => {
    const api = start()
    const fetch = globalThis.fetch
    let failing = true
    vi.stubGlobal('fetch', (url: string, init?: RequestInit) =>
      failing && url.endsWith('/similar')
        ? Promise.resolve(
            new Response(null, { status: 500, headers: { 'X-TicketFlow-Account': other.id } }),
          )
        : fetch(url, init),
    )
    api.setSimilar({ ready: true, items: [item] })
    renderAt('/tickets/ticket-1')
    expect(await screen.findByText('Similar tickets could not be loaded.')).toBeDefined()

    failing = false
    click('Try again')

    expect(await (await panel()).findByRole('link', { name: /^#2/ })).toBeDefined()
  })

  it('does not exist for a requester, whose page never asks', async () => {
    const api = start(user)
    renderAt('/tickets/ticket-1')

    expect(await screen.findByRole('heading', { name: '#1 VPN drops' })).toBeDefined()
    expect(screen.queryByText('Similar tickets')).toBeNull()
    expect(api.calls.some((call) => call.url.endsWith('/similar'))).toBe(false)
  })
})
