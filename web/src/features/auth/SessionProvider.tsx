import { useEffect, useState, type ReactNode } from 'react'
import { ApiError, post, request, resetAntiforgeryToken } from '../../lib/http'
import { SessionContext, type SessionState, type User } from './sessionContext'

export function SessionProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<SessionState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    let active = true
    request<User>('/api/auth/me').then(
      (user) => active && setState({ status: 'authenticated', user }),
      (error: unknown) => {
        if (!active) return
        const signedOut = error instanceof ApiError && error.status === 401
        setState({ status: signedOut ? 'anonymous' : 'unavailable' })
      },
    )
    return () => {
      active = false
    }
  }, [attempt])

  const signIn = async (email: string, password: string) => {
    const user = await post<User>('/api/auth/login', { email, password })
    resetAntiforgeryToken()
    setState({ status: 'authenticated', user })
  }

  const signOut = async () => {
    try {
      await post('/api/auth/logout')
    } catch (error) {
      // 401 means the session had already ended, which is the outcome we wanted.
      if (!(error instanceof ApiError && error.status === 401)) throw error
    }
    resetAntiforgeryToken()
    setState({ status: 'anonymous' })
  }

  const retry = () => {
    setState({ status: 'loading' })
    setAttempt((current) => current + 1)
  }

  return <SessionContext value={{ ...state, signIn, signOut, retry }}>{children}</SessionContext>
}
