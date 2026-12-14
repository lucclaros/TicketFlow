import { Navigate, Outlet, Route, Routes, useLocation } from 'react-router'
import { AppLayout } from '../components/AppLayout'
import { RegisterPage } from '../features/auth/RegisterPage'
import { useSession } from '../features/auth/sessionContext'
import { SessionNotice } from '../features/auth/SessionNotice'
import { SessionProvider } from '../features/auth/SessionProvider'
import { SignInPage } from '../features/auth/SignInPage'
import { HomePage } from '../pages/HomePage'
import { NewTicketPage } from '../features/tickets/NewTicketPage'
import { TicketDetailPage } from '../features/tickets/TicketDetailPage'
import { TicketListPage } from '../features/tickets/TicketListPage'

export function App() {
  return (
    <SessionProvider>
      <AppRoutes />
    </SessionProvider>
  )
}

function AppRoutes() {
  const session = useSession()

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
          <Route path="/" element={<HomePage />} />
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
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      ) : (
        <Route path="*" element={<RequireSignIn />} />
      )}
    </Routes>
  )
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
