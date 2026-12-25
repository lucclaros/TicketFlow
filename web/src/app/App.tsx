import { useState } from 'react'
import { Navigate, Outlet, Route, Routes, useLocation } from 'react-router'
import { AppLayout } from '../components/AppLayout'
import { RegisterPage } from '../features/auth/RegisterPage'
import { useSession } from '../features/auth/sessionContext'
import { SessionNotice } from '../features/auth/SessionNotice'
import { SessionProvider } from '../features/auth/SessionProvider'
import { SignInPage } from '../features/auth/SignInPage'
import { DashboardPage } from '../pages/DashboardPage'
import { NewTicketPage } from '../features/tickets/NewTicketPage'
import { RunsPage } from '../features/ai/RunsPage'
import { AskPage } from '../features/knowledge/AskPage'
import { DocumentPage } from '../features/knowledge/DocumentPage'
import { DocumentsPage } from '../features/knowledge/DocumentsPage'
import { TicketDetailPage } from '../features/tickets/TicketDetailPage'
import { TicketListPage } from '../features/tickets/TicketListPage'
import { AccessTokensPage } from '../features/tokens/AccessTokensPage'

export function App() {
  return (
    <SessionProvider>
      <AppRoutes />
    </SessionProvider>
  )
}

function AppRoutes() {
  const session = useSession()
  const handover = useAccountHandover(
    session.status === 'authenticated' ? session.user.id : undefined,
  )

  if (session.status === 'loading') {
    return (
      <p role="status" className="text-muted p-8">
        Loading TicketFlow…
      </p>
    )
  }

  if (session.status === 'unavailable') {
    return (
      <main className="card mx-auto mt-16 max-w-sm space-y-3">
        <SessionNotice />
        <h1 className="font-semibold">TicketFlow is unavailable</h1>
        <p role="alert">
          Your session could not be checked, so nothing else will be sent. The server may be down:
          try again in a moment, or reload the page.
        </p>
        <button type="button" className="button" onClick={session.retry}>
          Try again
        </button>
      </main>
    )
  }

  // Before any page mounts, so that nothing is loaded for the new account with the old address.
  if (handover) return <Navigate to={handover} replace />

  return (
    <Routes>
      <Route element={<AnonymousOnly />}>
        <Route path="/sign-in" element={<SignInPage />} />
        <Route path="/register" element={<RegisterPage />} />
      </Route>
      {session.status === 'authenticated' ? (
        // Keyed by account: when it changes, every page is rebuilt and the previous data and
        // drafts are gone.
        <Route element={<AppLayout key={session.user.id} user={session.user} />}>
          <Route path="/" element={<DashboardPage />} />
          <Route path="/tickets" element={<TicketListPage />} />
          <Route
            path="/tickets/new"
            element={
              session.user.role === 'Requester' ? (
                <NewTicketPage />
              ) : (
                <Navigate to="/tickets" replace />
              )
            }
          />
          <Route path="/tickets/:id" element={<TicketDetailPage />} />
          {session.user.role !== 'Requester' && <Route path="/knowledge" element={<AskPage />} />}
          {session.user.role !== 'Requester' && (
            <Route path="/knowledge/documents" element={<DocumentsPage />} />
          )}
          {session.user.role !== 'Requester' && (
            <Route path="/knowledge/documents/:id" element={<DocumentPage />} />
          )}
          {session.user.role !== 'Requester' && <Route path="/ai-runs" element={<RunsPage />} />}
          {session.user.role !== 'Requester' && (
            <Route path="/access-tokens" element={<AccessTokensPage />} />
          )}
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      ) : (
        <Route path="*" element={<RequireSignIn />} />
      )}
    </Routes>
  )
}

/**
 * The address and the navigation state can hold what an account searched for. When a different one
 * takes over, returns the same page without them, to replace the current entry. Addresses already in
 * the browser history stay there. Signing in again with the same account changes nothing.
 */
function useAccountHandover(accountId: string | undefined) {
  const location = useLocation()
  // The last account signed in while the app has been open.
  const [owner, setOwner] = useState(accountId)

  if (!accountId || accountId === owner) return null

  if (owner !== undefined) {
    // Signing in as someone else happens on a page that remembers where to go next.
    const entering = location.pathname === '/sign-in' || location.pathname === '/register'
    const from = (location.state as { from?: string } | null)?.from
    const path = entering ? (from?.split('?')[0] ?? '/') : location.pathname

    if (path !== location.pathname || location.search || location.state !== null) return path
  }

  setOwner(accountId)
  return null
}

/** Remembers the requested page so that signing in returns to it. */
function RequireSignIn() {
  const { pathname, search } = useLocation()
  return <Navigate to="/sign-in" replace state={{ from: pathname + search }} />
}

function AnonymousOnly() {
  const session = useSession()
  const state = useLocation().state as { from?: string } | null

  return session.status === 'authenticated' ? (
    <Navigate to={state?.from ?? '/'} replace />
  ) : (
    <Outlet />
  )
}
