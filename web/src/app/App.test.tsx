import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { resetAntiforgeryToken } from '../lib/http'
import { App } from './App'

const user = { id: '1', email: 'ana@example.test', displayName: 'Ana', role: 'Requester' }

const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status })

type Call = { url: string; method: string; token?: string; body?: Record<string, unknown> }

/** A small in-memory stand-in for the API that issues a new token on every request for one. */
function fakeApi(options: { signedIn?: boolean; database?: string; rejectFirstWrite?: boolean } = {}) {
  let signedIn = options.signedIn ?? false
  let tokens = 0
  let reject = options.rejectFirstWrite ?? false
  const calls: Call[] = []

  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    const headers = init?.headers as Record<string, string> | undefined
    const body = init?.body ? (JSON.parse(init.body as string) as Record<string, unknown>) : undefined
    calls.push({ url, method, token: headers?.['X-XSRF-TOKEN'], body })

    if (url === '/api/auth/antiforgery') return json(200, { token: `token-${++tokens}` })
    if (url === '/api/auth/me') return signedIn ? json(200, user) : json(401)
    if (url === '/api/health') {
      const database = options.database ?? 'Reachable'
      return json(database === 'Reachable' ? 200 : 503, { database })
    }
    if (reject) {
      reject = false
      return json(400, { code: 'antiforgery_failed' })
    }
    if (url === '/api/auth/register') return json(201)
    if (url === '/api/auth/login') {
      if (body?.password !== 'right password') return json(401, { title: 'Invalid email or password.' })
      signedIn = true
      return json(200, user)
    }
    signedIn = false
    return json(204)
  })

  return calls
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
  resetAntiforgeryToken()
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
    const calls = fakeApi()
    renderAt('/')

    await signIn()
    await screen.findByRole('heading', { name: 'Welcome, Ana' })
    click(/Ana/)
    click('Sign out')

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeDefined()
    const writes = calls.filter((call) => call.method === 'POST')
    expect(writes.map((call) => [call.url, call.token])).toEqual([
      ['/api/auth/login', 'token-1'],
      ['/api/auth/logout', 'token-2'],
    ])
  })

  it('retries once with a fresh token when the token is stale', async () => {
    const calls = fakeApi({ rejectFirstWrite: true })
    renderAt('/')

    await signIn()

    expect(await screen.findByRole('heading', { name: 'Welcome, Ana' })).toBeDefined()
    expect(calls.filter((call) => call.method === 'POST').map((call) => call.token)).toEqual([
      'token-1',
      'token-2',
    ])
  })

  it('shows why signing in failed', async () => {
    fakeApi()
    renderAt('/')

    await signIn('wrong password')

    expect((await screen.findByRole('alert')).textContent).toContain('Invalid email or password.')
  })

  it('validates the registration form before calling the API', async () => {
    const calls = fakeApi()
    renderAt('/register')
    await screen.findByRole('heading', { name: 'Create an account' })

    click('Create account')

    expect(screen.getByLabelText('Name').getAttribute('aria-invalid')).toBe('true')
    expect(screen.getByLabelText('Email').getAttribute('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(screen.getByLabelText('Name'))
    expect(calls.filter((call) => call.method === 'POST')).toEqual([])
  })

  it('registers without offering a role, then asks the user to sign in', async () => {
    const calls = fakeApi()
    renderAt('/register')
    await screen.findByRole('heading', { name: 'Create an account' })
    expect(screen.queryByLabelText(/role/i)).toBeNull()

    type('Name', 'Ana')
    type('Email', user.email)
    type('Password', 'right password')
    click('Create account')

    await waitFor(() => expect(screen.getByRole('status').textContent).toContain('Account created'))
    const sent = calls.find((call) => call.url === '/api/auth/register')?.body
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
