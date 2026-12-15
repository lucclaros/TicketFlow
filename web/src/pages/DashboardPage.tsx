import { Link } from 'react-router'
import { LoadError, Loading } from '../components/LoadState'
import { roleNames, useSession } from '../features/auth/sessionContext'
import { HealthStatus } from '../features/health/HealthStatus'
import { listPath, parseListQuery, type ListQuery } from '../features/tickets/listQuery'
import type { DashboardSummary } from '../features/tickets/ticket'
import { useResource } from '../lib/useResource'

/** The list that shows exactly the tickets behind a number. */
function listOf(filters: Partial<ListQuery>) {
  return listPath({ ...parseListQuery(new URLSearchParams(), true), ...filters })
}

export function DashboardPage() {
  const session = useSession()
  const { loading, data, retry } = useResource<DashboardSummary>('/api/dashboard/summary')
  if (session.status !== 'authenticated') return null
  const isRequester = session.user.role === 'Requester'

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold">Dashboard</h1>
          <p className="text-muted mt-1">
            Welcome, {session.user.displayName}. You are signed in as{' '}
            {roleNames[session.user.role]}.{' '}
            <Link className="text-accent underline" to="/tickets">
              {isRequester ? 'View your tickets' : 'View all tickets'}
            </Link>
          </p>
        </div>
        {isRequester && (
          <Link className="button button-primary" to="/tickets/new">
            New ticket
          </Link>
        )}
      </div>

      {loading ? (
        <Loading label="Loading the dashboard…" />
      ) : !data ? (
        <LoadError message="The dashboard could not be loaded." onRetry={retry} />
      ) : (
        <>
          <section aria-labelledby="summary-title" className="space-y-2">
            <h2 id="summary-title" className="text-lg font-semibold">
              {isRequester ? 'Your tickets' : 'All tickets'}
            </h2>
            <ul className="grid grid-cols-2 gap-3 lg:grid-cols-4">
              <Card
                label="Open"
                value={data.open}
                hint="Not started yet"
                to={listOf({ status: 'Open' })}
              />
              <Card
                label="Unassigned"
                value={data.unassigned}
                hint="Open, with no one assigned"
                to={listOf({ status: 'Open', assignment: 'Unassigned' })}
              />
              <Card
                label="In progress"
                value={data.inProgress}
                hint="Being worked on"
                to={listOf({ status: 'InProgress' })}
              />
              <Card
                label="Resolved in the last 7 days"
                value={data.resolvedLast7Days}
                hint="Including those closed since"
                to={listOf({ resolved: 'Last7Days' })}
              />
            </ul>
          </section>
          <PriorityChart counts={data.openByPriority} />
        </>
      )}
      <HealthStatus />
    </div>
  )
}

function Card({
  label,
  value,
  hint,
  to,
}: {
  label: string
  value: number
  hint: string
  to: string
}) {
  return (
    <li>
      <Link
        to={to}
        aria-label={`${label}: ${value}`}
        className="card border-control hover:border-accent flex h-full flex-col gap-1 !p-4"
      >
        <span className="text-sm font-medium">{label}</span>
        <span className="text-3xl font-semibold">{value}</span>
        <span className="text-muted text-xs">{hint}</span>
      </Link>
    </li>
  )
}

/**
 * One measure over four ordered categories: bars of one color, each with its name and value written
 * next to it. It is a table, so it reads the same without seeing the bars.
 */
function PriorityChart({ counts }: { counts: DashboardSummary['openByPriority'] }) {
  const largest = Math.max(1, ...counts.map(({ count }) => count))
  const total = counts.reduce((sum, { count }) => sum + count, 0)

  return (
    <div className="card space-y-3">
      <table className="w-full text-sm">
        <caption className="mb-3 text-left text-base font-semibold">
          Open tickets by priority
        </caption>
        <thead className="sr-only">
          <tr>
            <th scope="col">Priority</th>
            <th scope="col">Open tickets</th>
          </tr>
        </thead>
        <tbody>
          {counts.map(({ priority, count }) => (
            <tr key={priority}>
              <th scope="row" className="w-20 py-1.5 text-left font-medium">
                {priority}
              </th>
              <td className="py-1.5">
                <div className="flex items-center gap-2">
                  <div aria-hidden="true" className="border-control flex-1 border-l py-0.5">
                    <div
                      className="bg-accent h-3 rounded-r-sm"
                      style={{ width: `${(count / largest) * 100}%` }}
                    />
                  </div>
                  <span className="w-12 text-right tabular-nums">{count}</span>
                </div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {total === 0 && <p className="text-muted text-sm">There are no open tickets right now.</p>}
    </div>
  )
}
