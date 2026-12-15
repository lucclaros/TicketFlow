import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { ApiError, isSessionRejection, request, send, submit, type WriteMethod } from '../../lib/http'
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

function explainChange(previousId: string | undefined, after: SessionState, what: string) {
  if (after.status === 'anonymous') {
    return `${what} your session changed or expired. You are not signed in. Please try again.`
  }
  if (after.status !== 'authenticated') return `${what} your session could not be confirmed.`

  const { id, displayName, email } = after.user
  return `${what} your session changed. You are ${previousId === id ? 'still' : 'now'} signed in as ${displayName} (${email}). Check the account before trying again.`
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

  const userId = snapshot.state.status === 'authenticated' ? snapshot.state.user.id : undefined

  const refresh = useCallback(async () => {
    const next = await loadSession()
    setSnapshot(next)
    return next
  }, [])

  /**
   * Runs a write with the token of the account shown when the user started it. If the server rejects
   * it because of the session, shows the real session and leaves retrying to the user.
   */
  const write = async <T,>(url: string, payload?: unknown, method: WriteMethod = 'POST') => {
    if (!snapshot.token) throw new Error('There is no session to write with.')
    setNotice('')
    try {
      return await submit<T>(method, url, snapshot.token, payload)
    } catch (error) {
      // Signing out of a session that already ended is not a problem to report.
      const alreadySignedOut =
        url === '/api/auth/logout' && error instanceof ApiError && error.status === 401
      if (isSessionRejection(error) && !alreadySignedOut) {
        const next = await refresh()
        setNotice(explainChange(userId, next.state, 'This action was not completed because'))
      }
      throw error
    }
  }

  /**
   * Reads are authorized by the cookie alone, which another tab can change, so the answer is only
   * accepted if the server produced it for the account on screen.
   */
  const read = useCallback(
    async <T,>(url: string): Promise<T> => {
      try {
        const { body, account } = await send<T>(url)
        if (account === userId) return body
      } catch (error) {
        const otherAccount =
          error instanceof ApiError && error.account !== undefined && error.account !== userId
        if (!otherAccount && !isSessionRejection(error)) throw error
      }

      const next = await refresh()
      setNotice(explainChange(userId, next.state, 'The page was reloaded because'))
      throw new Error('The response belongs to another session.')
    },
    [userId, refresh],
  )

  const register = (registration: Registration) => write<void>('/api/auth/register', registration)

  const signIn = async (email: string, password: string) => {
    await write('/api/auth/login', { email, password })
    return (await refresh()).state.status !== 'anonymous'
  }

  const signOut = async () => {
    try {
      await write('/api/auth/logout')
    } catch (error) {
      // 401 means the session had already ended, which is the outcome we wanted.
      if (!(error instanceof ApiError && error.status === 401)) throw error
    }
    return (await refresh()).state.status !== 'authenticated'
  }

  const retry = () => {
    setSnapshot({ state: { status: 'loading' } })
    setNotice('')
    setAttempt((current) => current + 1)
  }

  const dismissNotice = () => setNotice('')

  return (
    <SessionContext
      value={{
        ...snapshot.state,
        notice,
        dismissNotice,
        register,
        signIn,
        signOut,
        read,
        write,
        retry,
      }}
    >
      {children}
    </SessionContext>
  )
}
