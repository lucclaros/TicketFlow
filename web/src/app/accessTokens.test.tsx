import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user, type Account } from './fakeApi'

const secret = 'tfp_the-value-that-is-shown-once'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

type Stored = { id: string; name: string; expired?: boolean }

function signedInAs(account: Account, ...names: Stored[]) {
  const api = fakeApi({ signedIn: true })
  api.switchAccount(account)
  let stored = names.map((token) => ({
    scopes: ['tickets:read'],
    createdAt: '2026-03-01T13:00:00Z',
    expiresAt: '2026-03-31T13:00:00Z',
    expired: false,
    ...token,
  }))
  api.onAccessTokens((method, url, body) => {
    if (method === 'GET') return { status: 200, body: stored }
    if (method === 'POST') {
      const { name, scopes } = body as { name: string; scopes: string[] }
      const token = { id: 'new', createdAt: '2026-03-02T13:00:00Z', expiresAt: '2026-04-01T13:00:00Z', expired: false }
      stored = [{ ...token, name, scopes }, ...stored]
      return { status: 201, body: { id: 'new', token: secret, expiresAt: token.expiresAt } }
    }
    const id = url.split('/')[3]
    stored = id ? stored.filter((token) => token.id !== id) : []
    return { status: 204 }
  })
  return api
}

const items = () => within(screen.getByRole('region', { name: 'Your tokens' })).queryAllByRole('listitem')
const value = () => screen.getByLabelText('Your new token') as HTMLInputElement

describe('access tokens', () => {
  it('shows a new token once', async () => {
    const api = signedInAs(other)
    const copied = vi.fn(async () => {})
    vi.stubGlobal('navigator', { clipboard: { writeText: copied } })
    renderAt('/')
    fireEvent.click(await screen.findByRole('button', { name: /Account:/ }))
    fireEvent.click(screen.getByRole('link', { name: 'Access tokens' }))
    await screen.findByText('You have no tokens.')

    type('Name', '  Desktop  ')
    fireEvent.click(screen.getByLabelText('Search the knowledge base'))
    const create = screen.getByRole('button', { name: 'Create token' })
    fireEvent.click(create)
    fireEvent.click(create)

    const heading = await screen.findByRole('heading', { name: 'Token created: Desktop' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(value().value).toBe(secret)
    expect(api.writes().map((call) => call.body)).toEqual([
      { name: 'Desktop', scopes: ['tickets:read'], expiresInDays: 30 },
    ])
    click('Copy')
    await screen.findByText('Copied.')
    expect(copied).toHaveBeenCalledWith(secret)
    await waitFor(() => expect(items().map((item) => item.querySelector('p')!.textContent)).toEqual(['Desktop']))

    click('Done, hide it')
    expect(document.body.innerHTML).not.toContain(secret)
    expect(screen.getByRole('button', { name: 'Create token' })).toBeTruthy()
  })

  it('selects the token when it cannot copy it', async () => {
    signedInAs(other)
    vi.stubGlobal('navigator', {})
    renderAt('/access-tokens')
    await screen.findByText('You have no tokens.')
    type('Name', 'Desktop')
    click('Create token')
    await screen.findByRole('heading', { name: 'Token created: Desktop' })
    click('Copy')
    await screen.findByText(/It could not be copied/)
    expect(value().selectionEnd).toBe(secret.length)
  })

  it('checks the form before it sends anything', async () => {
    const api = signedInAs(other)
    renderAt('/access-tokens')
    await screen.findByText('You have no tokens.')
    fireEvent.click(screen.getByLabelText('Read tickets'))
    fireEvent.click(screen.getByLabelText('Search the knowledge base'))
    click('Create token')
    expect(screen.getByText('Give the token a name.')).toBeTruthy()
    expect(screen.getByText('Choose at least one permission.')).toBeTruthy()
    expect(api.writes()).toEqual([])
  })

  it('explains why there is no token', async () => {
    const api = signedInAs(other)
    renderAt('/access-tokens')
    await screen.findByText('You have no tokens.')
    api.onAccessTokens((method) =>
      method === 'GET'
        ? { status: 200, body: [] }
        : { status: 409, body: { code: 'access_token_limit', title: 'You already have 20 tokens. Revoke one first.' } },
    )
    type('Name', 'Desktop')
    click('Create token')
    expect((await screen.findByRole('alert')).textContent).toBe('You already have 20 tokens. Revoke one first.')

    api.setDataAvailable(false)
    click('Create token')
    await screen.findByText(/^It could not be confirmed. If the token is in your list/)
  })

  it('revokes one token after a confirmation', async () => {
    const api = signedInAs(other, { id: 'a', name: 'Laptop' }, { id: 'b', name: 'Old', expired: true })
    renderAt('/access-tokens')
    await screen.findByText('Laptop')
    const [laptop, old] = items().map((item) => item.textContent)
    expect(laptop).toMatch(/Read tickets · Created .* · Expires /)
    expect(old).toMatch(/ · Expired /)

    click('Revoke Laptop…')
    expect(document.activeElement?.textContent).toBe('Cancel')
    click('Cancel')
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Revoke Laptop…' }))
    expect(api.writes()).toEqual([])

    click('Revoke Laptop…')
    click('Confirm: revoke')
    await screen.findByText('Revoked: Laptop.')
    await waitFor(() => expect(items()).toHaveLength(1))
    expect(api.writes().map(({ method, url }) => [method, url])).toEqual([['DELETE', '/api/access-tokens/a']])
  })

  it('revokes all of them, and hides the value of a new one', async () => {
    const api = signedInAs(other, { id: 'a', name: 'Laptop' })
    renderAt('/access-tokens')
    await screen.findByText('Laptop')
    type('Name', 'Desktop')
    click('Create token')
    await screen.findByRole('heading', { name: 'Token created: Desktop' })
    fireEvent.click(await screen.findByRole('button', { name: 'Revoke all…' }))
    click('Confirm: revoke all')
    await screen.findByText('All your tokens are revoked.')
    await screen.findByText('You have no tokens.')
    expect(document.body.innerHTML).not.toContain(secret)
    expect(api.writes().at(-1)).toMatchObject({ method: 'DELETE', url: '/api/access-tokens' })
  })

  it('says when a token may still work', async () => {
    const api = signedInAs(other, { id: 'a', name: 'Laptop' })
    renderAt('/access-tokens')
    fireEvent.click(await screen.findByRole('button', { name: 'Revoke Laptop…' }))
    api.setDataAvailable(false)
    click('Confirm: revoke')
    expect((await screen.findByRole('alert')).textContent).toContain('it may still work')
    expect(screen.getByText('Laptop')).toBeTruthy()
  })

  it('is not for requesters', async () => {
    const api = signedInAs(user)
    renderAt('/access-tokens')
    await screen.findByRole('heading', { name: 'Dashboard' })
    fireEvent.click(screen.getByRole('button', { name: /Account:/ }))
    expect(screen.queryByRole('link', { name: 'Access tokens' })).toBeNull()
    expect(api.calls.some((call) => call.url.startsWith('/api/access-tokens'))).toBe(false)
  })
})
