import { cleanup, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user } from './fakeApi'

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

    expect(await screen.findByText('Welcome, Ana.', { exact: false })).toBeDefined()
  })

  it('signs in, then signs out with a new antiforgery token', async () => {
    const api = fakeApi()
    renderAt('/')

    await signIn()
    await screen.findByText('Welcome, Ana.', { exact: false })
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
    await screen.findByText('Welcome, Ana.', { exact: false })
    api.switchAccount(other)

    click(/Ana/)
    click('Sign out')

    expect(await screen.findByText('Welcome, Bea.', { exact: false })).toBeDefined()
    expect(screen.getByRole('alert').textContent).toContain('You are now signed in as Bea')
    expect(api.writes()).toHaveLength(1)

    // Signing out the account now on screen is the user's decision.
    click(/Bea/)
    click('Sign out')
    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
    expect(api.writes()).toHaveLength(2)
  })

  it('shows the account that remains when a sign out does not end the session', async () => {
    const api = fakeApi({ signedIn: true })
    const answer = window.fetch
    let kept = false
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      const response = await answer(url, init)
      // The first sign out is accepted, but the cookie still belongs to the same account.
      if (url === '/api/auth/logout' && !kept) {
        kept = true
        api.switchAccount(user)
      }
      return response
    })
    renderAt('/')
    await screen.findByText('Welcome, Ana.', { exact: false })

    click(/Ana/)
    click('Sign out')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Your session was not ended')
    expect(alert.textContent).toContain(`${user.displayName} (${user.email})`)
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Sign out' }).disabled).toBe(false)
    expect(api.writes()).toHaveLength(1)

    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
    expect(api.writes().map((call) => call.url)).toEqual(['/api/auth/logout', '/api/auth/logout'])
  })

  it('never pairs the account on screen with a token from another session', async () => {
    // The account changes between the first thing the page reads and anything it reads later.
    const api = fakeApi({ signedIn: true, switchAfterFirstRead: other })
    // The dashboard's own read would notice the change first; hold it, so the write is what does.
    const answer = window.fetch
    vi.stubGlobal('fetch', (url: string, init?: RequestInit) =>
      url === '/api/dashboard/summary' ? new Promise(() => {}) : answer(url, init),
    )
    renderAt('/')
    await screen.findByText('Welcome, Ana.', { exact: false })

    click(/Ana/)
    click('Sign out')

    expect(await screen.findByText('Welcome, Bea.', { exact: false })).toBeDefined()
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
    expect(await screen.findByText('Welcome, Ana.', { exact: false })).toBeDefined()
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
    expect(await screen.findByText('Welcome, Ana.', { exact: false })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it('does not repeat a rejected write when the session cannot be read either', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/')
    await screen.findByText('Welcome, Ana.', { exact: false })
    api.expireTokens()
    api.setSessionAvailable(false)

    click(/Ana/)
    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'TicketFlow is unavailable' })).toBeDefined()
    expect(screen.getByText('This action was not completed', { exact: false })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it('does not sign in over an account opened in another tab', async () => {
    const api = fakeApi()
    renderAt('/')
    await screen.findByRole('heading', { name: 'Sign in' })
    api.switchAccount(other)

    await signIn()

    expect(await screen.findByText('Welcome, Bea.', { exact: false })).toBeDefined()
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
    expect(await screen.findByText('Welcome, Ana.', { exact: false })).toBeDefined()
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

  it('lets the user try again when no session follows an accepted sign in', async () => {
    const api = fakeApi()
    const answer = window.fetch
    let lost = false
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      const response = await answer(url, init)
      // The first sign in is accepted, but the session it should have started is not there.
      if (url === '/api/auth/login' && !lost) {
        lost = true
        api.switchAccount(null)
      }
      return response
    })
    renderAt('/')

    await signIn()

    expect((await screen.findByRole('alert')).textContent).toContain(
      'Your session could not be confirmed',
    )
    const button = screen.getByRole<HTMLButtonElement>('button', { name: 'Sign in' })
    expect(button.disabled).toBe(false)
    expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe(user.email)
    expect(api.writes()).toHaveLength(1)

    click('Sign in')

    expect(await screen.findByText('Welcome, Ana.', { exact: false })).toBeDefined()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(api.writes().map((call) => call.url)).toEqual(['/api/auth/login', '/api/auth/login'])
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
