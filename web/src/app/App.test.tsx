import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { App } from './App'

type Account = { id: string; email: string; displayName: string; role: string }

const user: Account = { id: '1', email: 'ana@example.test', displayName: 'Ana', role: 'Requester' }
const other: Account = { id: '2', email: 'bea@example.test', displayName: 'Bea', role: 'SupportAgent' }

const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status })

type Call = { url: string; method: string; token?: string; body?: Record<string, unknown> }

/**
 * A small in-memory stand-in for the API. Like the real one, each token is bound to the account that
 * requested it, so a write is rejected when the account has changed since then.
 */
function fakeApi(
  options: { signedIn?: boolean; database?: string; switchAfterFirstRead?: Account } = {},
) {
  let current: Account | null = options.signedIn ? user : null
  let issued = 0
  let keys = 0
  let reads = 0
  let sessionAvailable = true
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
    if (!token?.startsWith(`${owner()}:`)) return json(400, { code: 'antiforgery_failed' })
    if (url === '/api/auth/register') return json(201)
    if (url === '/api/auth/login') {
      if (body?.password !== 'right password') return json(401, { title: 'Invalid email or password.' })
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

const renderAt = (path: string) =>
  render(
    <MemoryRouter initialEntries={[path]}>
      <App />
    </MemoryRouter>,
  )

const type = (label: string, value: string) =>
  fireEvent.change(screen.getByLabelText(label), { target: { value } })

const click = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))

async function signIn(password = 'right password') {
  await screen.findByRole('heading', { name: 'Sign in' })
  type('Email', user.email)
  type('Password', password)
  click('Sign in')
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  delete document.documentElement.dataset.theme
})

describe('authentication', () => {
  it('sends visitors without a session to sign in', async () => {
    fakeApi()

    renderAt('/')

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
  })

  it('keeps an existing session when the page loads', async () => {
    fakeApi({ signedIn: true })

    renderAt('/sign-in')

    expect(await screen.findByRole('heading', { name: 'Welcome, Ana' })).toBeDefined()
  })

  it('signs in, then signs out with a new antiforgery token', async () => {
    const api = fakeApi()
    renderAt('/')

    await signIn()
    await screen.findByRole('heading', { name: 'Welcome, Ana' })
    click(/Ana/)
    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
    const [login, logout] = api.writes()
    expect([login.url, logout.url]).toEqual(['/api/auth/login', '/api/auth/logout'])
    expect(logout.token).not.toBe(login.token)
  })

  it('does not repeat a sign out when another account took over, and shows that account', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/')
    await screen.findByRole('heading', { name: 'Welcome, Ana' })
    api.switchAccount(other)

    click(/Ana/)
    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'Welcome, Bea' })).toBeDefined()
    expect(screen.getByRole('alert').textContent).toContain('You are now signed in as Bea')
    expect(api.writes()).toHaveLength(1)

    // Signing out the account now on screen is the user's decision.
    click(/Bea/)
    click('Sign out')
    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
    expect(api.writes()).toHaveLength(2)
  })

  it('never pairs the account on screen with a token from another session', async () => {
    // The account changes between the first thing the page reads and anything it reads later.
    const api = fakeApi({ signedIn: true, switchAfterFirstRead: other })
    renderAt('/')
    await screen.findByRole('heading', { name: 'Welcome, Ana' })

    click(/Ana/)
    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'Welcome, Bea' })).toBeDefined()
    expect(api.account()).toEqual(other)
    expect(api.writes()).toHaveLength(1)
    expect(api.writes()[0].token).toMatch(new RegExp(`^0:${user.id}:`))
  })

  it('sends nothing while the session cannot be read, and recovers on request', async () => {
    const api = fakeApi()
    api.setSessionAvailable(false)
    renderAt('/')

    expect((await screen.findByRole('alert')).textContent).toContain('could not be checked')
    expect(screen.queryByRole('button', { name: 'Sign in' })).toBeNull()

    api.setSessionAvailable(true)
    click('Try again')
    await signIn()
    expect(await screen.findByRole('heading', { name: 'Welcome, Ana' })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it('stops and offers recovery when the session cannot be read after signing in', async () => {
    const api = fakeApi()
    renderAt('/')
    await screen.findByRole('heading', { name: 'Sign in' })
    api.setSessionAvailable(false)

    await signIn()

    expect(await screen.findByRole('heading', { name: 'TicketFlow is unavailable' })).toBeDefined()
    api.setSessionAvailable(true)
    click('Try again')
    expect(await screen.findByRole('heading', { name: 'Welcome, Ana' })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it('does not repeat a rejected write when the session cannot be read either', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/')
    await screen.findByRole('heading', { name: 'Welcome, Ana' })
    api.expireTokens()
    api.setSessionAvailable(false)

    click(/Ana/)
    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'TicketFlow is unavailable' })).toBeDefined()
    expect(screen.getByText('This action was not completed.', { exact: false })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it('does not sign in over an account opened in another tab', async () => {
    const api = fakeApi()
    renderAt('/')
    await screen.findByRole('heading', { name: 'Sign in' })
    api.switchAccount(other)

    await signIn()

    expect(await screen.findByRole('heading', { name: 'Welcome, Bea' })).toBeDefined()
    expect(screen.getByRole('alert').textContent).toContain('was not completed')
    expect(api.writes()).toHaveLength(1)
  })

  it('keeps the form and waits for the user when the token is no longer valid', async () => {
    const api = fakeApi()
    renderAt('/')
    await screen.findByRole('heading', { name: 'Sign in' })
    api.expireTokens()

    await signIn()

    expect((await screen.findByRole('alert')).textContent).toContain('was not completed')
    expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe(user.email)
    expect(api.writes()).toHaveLength(1)

    click('Sign in')
    expect(await screen.findByRole('heading', { name: 'Welcome, Ana' })).toBeDefined()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(api.writes()).toHaveLength(2)
  })

  it('does not repeat a registration when the token is no longer valid', async () => {
    const api = fakeApi()
    renderAt('/register')
    await screen.findByRole('heading', { name: 'Create an account' })
    api.expireTokens()

    type('Name', 'Ana')
    type('Email', user.email)
    type('Password', 'right password')
    click('Create account')

    expect((await screen.findByRole('alert')).textContent).toContain('was not completed')
    expect(screen.getByRole('heading', { name: 'Create an account' })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it('shows why signing in failed', async () => {
    fakeApi()
    renderAt('/')

    await signIn('wrong password')

    expect((await screen.findByRole('alert')).textContent).toContain('Invalid email or password.')
  })

  it('validates the registration form before calling the API', async () => {
    const api = fakeApi()
    renderAt('/register')
    await screen.findByRole('heading', { name: 'Create an account' })

    click('Create account')

    expect(screen.getByLabelText('Name').getAttribute('aria-invalid')).toBe('true')
    expect(screen.getByLabelText('Email').getAttribute('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(screen.getByLabelText('Name'))
    expect(api.writes()).toEqual([])
  })

  it('registers without offering a role, then asks the user to sign in', async () => {
    const api = fakeApi()
    renderAt('/register')
    await screen.findByRole('heading', { name: 'Create an account' })
    expect(screen.queryByLabelText(/role/i)).toBeNull()

    type('Name', 'Ana')
    type('Email', user.email)
    type('Password', 'right password')
    click('Create account')

    await waitFor(() => expect(screen.getByRole('status').textContent).toContain('Account created'))
    const sent = api.calls.find((call) => call.url === '/api/auth/register')?.body
    expect(Object.keys(sent ?? {}).sort()).toEqual(['displayName', 'email', 'password'])
  })
})

describe('layout', () => {
  it('applies the chosen theme', async () => {
    fakeApi()
    renderAt('/sign-in')
    await screen.findByRole('heading', { name: 'Sign in' })

    type('Theme', 'dark')

    expect(document.documentElement.dataset.theme).toBe('dark')
  })

  it.each([
    ['Reachable', 'API and database are available'],
    ['Unreachable', 'API is running, but the database is unreachable'],
  ])('shows the system status reported by the API (%s)', async (database, message) => {
    fakeApi({ signedIn: true, database })

    renderAt('/')

    expect(await screen.findByText(message, { exact: false })).toBeDefined()
  })
})
