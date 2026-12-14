import { useEffect, useState, type ReactNode } from 'react'
import { ApiError, isStaleToken, post, renewAntiforgeryToken, request } from '../../lib/http'
import { SessionContext, type Registration, type SessionState, type User } from './sessionContext'

/** Asks the server which account, if any, the cookie belongs to right now. */
async function loadSession(): Promise<SessionState> {
  try {
    return { status: 'authenticated', user: await request<User>('/api/auth/me') }
  } catch (error) {
    const signedOut = error instanceof ApiError && error.status === 401
    return { status: signedOut ? 'anonymous' : 'unavailable' }
  }
}

function explainRejection(before: SessionState, after: SessionState) {
  if (after.status !== 'authenticated') {
    return 'This action was not completed because your session changed or expired. You are not signed in. Please try again.'
  }

  const { id, displayName, email } = after.user
  const same = before.status === 'authenticated' && before.user.id === id
  return `This action was not completed because your session changed. You are ${same ? 'still' : 'now'} signed in as ${displayName} (${email}). Check the account before trying again.`
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<SessionState>({ status: 'loading' })
  const [notice, setNotice] = useState('')
  const [attempt, setAttempt] = useState(0)

  /** Every change of account goes through here, so the token always matches what is shown. */
  const show = (next: SessionState) => {
    renewAntiforgeryToken()
    setState(next)
  }

  useEffect(() => {
    let active = true
    loadSession().then((next) => {
      if (!active) return
      renewAntiforgeryToken()
      setState(next)
    })
    return () => {
      active = false
    }
  }, [attempt])

  /** Runs a write. If the server rejects the token, shows the real session and leaves retrying to the user. */
  const write = async <T,>(operation: () => Promise<T>) => {
    setNotice('')
    try {
      return await operation()
    } catch (error) {
      if (isStaleToken(error)) {
        const next = await loadSession()
        show(next)
        setNotice(explainRejection(state, next))
      }
      throw error
    }
  }

  const register = (registration: Registration) =>
    write(() => post('/api/auth/register', registration))

  const signIn = async (email: string, password: string) => {
    const user = await write(() => post<User>('/api/auth/login', { email, password }))
    show({ status: 'authenticated', user })
  }

  const signOut = async () => {
    try {
      await write(() => post('/api/auth/logout'))
    } catch (error) {
      // 401 means the session had already ended, which is the outcome we wanted.
      if (!(error instanceof ApiError && error.status === 401)) throw error
    }
    show({ status: 'anonymous' })
  }

  const retry = () => {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  const dismissNotice = () => setNotice('')

  return (
    <SessionContext value={{ ...state, notice, dismissNotice, register, signIn, signOut, retry }}>
      {children}
    </SessionContext>
  )
}
