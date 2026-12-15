import { createContext, useContext } from 'react'
import type { WriteMethod } from '../../lib/http'

export type User = {
  id: string
  email: string
  displayName: string
  role: 'Administrator' | 'SupportAgent' | 'Requester'
}

export type SessionState =
  | { status: 'loading' }
  | { status: 'unavailable' }
  | { status: 'anonymous' }
  | { status: 'authenticated'; user: User }

export type Registration = { email: string; displayName: string; password: string }

export type Session = SessionState & {
  /** Explains why the last action was not completed; empty otherwise. */
  notice: string
  dismissNotice: () => void
  register: (registration: Registration) => Promise<void>
  /**
   * Resolves to false when the server accepted the credentials but then reported no session. If the
   * session cannot be read at all, the app shows that instead.
   */
  signIn: (email: string, password: string) => Promise<boolean>
  /**
   * Resolves to false when the server accepted the sign out but the session still belongs to an
   * account. The screen then shows that account.
   */
  signOut: () => Promise<boolean>
  /**
   * Reads private data for the account on screen. If the response belongs to another session, the
   * data is discarded, the real session is shown and this rejects.
   */
  read: <T>(url: string) => Promise<T>
  /** Writes as the account on screen. A rejected write is never repeated. */
  write: <T>(url: string, payload?: unknown, method?: WriteMethod) => Promise<T>
  retry: () => void
}

export const SessionContext = createContext<Session | null>(null)

export function useSession() {
  const session = useContext(SessionContext)
  if (!session) throw new Error('useSession must be used inside SessionProvider')
  return session
}

export const roleNames: Record<User['role'], string> = {
  Administrator: 'Administrator',
  SupportAgent: 'Support Agent',
  Requester: 'Requester',
}
