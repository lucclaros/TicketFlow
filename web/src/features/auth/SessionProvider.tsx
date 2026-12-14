import { useEffect, useState, type ReactNode } from 'react'
import { ApiError, isStaleToken, post, request } from '../../lib/http'
import { SessionContext, type Registration, type SessionState, type User } from './sessionContext'

/**
 * What the app knows about the session. The account and the antiforgery token arrive in one response
 * and are stored in one value, so a write can never carry a token that belongs to another account
 * than the one on screen.
 */
type Snapshot =
  | { state: Extract<SessionState, { status: 'loading' | 'unavailable' }>; token?: undefined }
  | { state: Extract<SessionState, { status: 'anonymous' | 'authenticated' }>; token: string }

const unavailable: Snapshot = { state: { status: 'unavailable' } }

/** Asks the server which account the cookie belongs to right now, and for a token issued to it. */
async function loadSession(): Promise<Snapshot> {
  try {
    const body = await request<{ token?: string; user?: User | null }>('/api/auth/antiforgery')
    if (!body?.token || body.user === undefined) return unavailable

    return {
      token: body.token,
      state: body.user ? { status: 'authenticated', user: body.user } : { status: 'anonymous' },
    }
  } catch {
    return unavailable
  }
}

function explainRejection(before: SessionState, after: SessionState) {
  if (after.status === 'anonymous') {
    return 'This action was not completed because your session changed or expired. You are not signed in. Please try again.'
  }
  if (after.status !== 'authenticated') return 'This action was not completed.'

  const { id, displayName, email } = after.user
  const same = before.status === 'authenticated' && before.user.id === id
  return `This action was not completed because your session changed. You are ${same ? 'still' : 'now'} signed in as ${displayName} (${email}). Check the account before trying again.`
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [snapshot, setSnapshot] = useState<Snapshot>({ state: { status: 'loading' } })
  const [notice, setNotice] = useState('')
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    let active = true
    loadSession().then((next) => {
      if (active) setSnapshot(next)
    })
    return () => {
      active = false
    }
  }, [attempt])

  const refresh = async () => {
    const next = await loadSession()
    setSnapshot(next)
    return next
  }

  /**
   * Runs a write with the token of the account shown when the user started it. If the server rejects
   * the token, shows the real session and leaves retrying to the user.
   */
  const write = async <T,>(url: string, payload?: unknown) => {
    if (!snapshot.token) throw new Error('There is no session to write with.')
    setNotice('')
    try {
      return await post<T>(url, snapshot.token, payload)
    } catch (error) {
      if (isStaleToken(error)) {
        const next = await refresh()
        setNotice(explainRejection(snapshot.state, next.state))
      }
      throw error
    }
  }

  const register = (registration: Registration) => write<void>('/api/auth/register', registration)

  const signIn = async (email: string, password: string) => {
    await write('/api/auth/login', { email, password })
    await refresh()
  }

  const signOut = async () => {
    try {
      await write('/api/auth/logout')
    } catch (error) {
      // 401 means the session had already ended, which is the outcome we wanted.
      if (!(error instanceof ApiError && error.status === 401)) throw error
    }
    await refresh()
  }

  const retry = () => {
    setSnapshot({ state: { status: 'loading' } })
    setNotice('')
    setAttempt((current) => current + 1)
  }

  const dismissNotice = () => setNotice('')

  return (
    <SessionContext
      value={{ ...snapshot.state, notice, dismissNotice, register, signIn, signOut, retry }}
    >
      {children}
    </SessionContext>
  )
}
