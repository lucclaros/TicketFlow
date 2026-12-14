import { Link } from 'react-router'
import { roleNames, useSession } from '../features/auth/sessionContext'
import { HealthStatus } from '../features/health/HealthStatus'

export function HomePage() {
  const session = useSession()
  if (session.status !== 'authenticated') return null

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold">Welcome, {session.user.displayName}</h1>
        <p className="text-muted mt-1">
          You are signed in as {roleNames[session.user.role]}.{' '}
          <Link className="text-accent underline" to="/tickets">
            {session.user.role === 'Requester' ? 'View your tickets' : 'View all tickets'}
          </Link>
        </p>
      </div>
      <HealthStatus />
    </div>
  )
}
