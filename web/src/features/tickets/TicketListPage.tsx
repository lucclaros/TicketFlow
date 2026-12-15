import { Link, useSearchParams } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import type { TicketPage, TicketSummary } from './ticket'
import { DateTime, PriorityBadge, StatusBadge } from './TicketBadges'

const pageSize = 20
const lastPage = 1_000_000

export function TicketListPage() {
  const session = useSession()
  const [params] = useSearchParams()
  const requested = Number(params.get('page') ?? 1)
  const page = Number.isInteger(requested) && requested >= 1 && requested <= lastPage ? requested : 1
  const { loading, data, retry } = useResource<TicketPage>(
    `/api/tickets?page=${page}&pageSize=${pageSize}`,
  )

  if (session.status !== 'authenticated') return null
  const isRequester = session.user.role === 'Requester'

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">{isRequester ? 'Your tickets' : 'All tickets'}</h1>
        {isRequester && (
          <Link className="button button-primary" to="/tickets/new">
            New ticket
          </Link>
        )}
      </div>

      {loading ? (
        <Loading label="Loading tickets…" />
      ) : !data ? (
        <LoadError message="The tickets could not be loaded." onRetry={retry} />
      ) : data.totalCount === 0 ? (
        <p className="card">
          {isRequester ? 'You have not created any tickets yet.' : 'There are no tickets yet.'}
        </p>
      ) : (
        <Results data={data} showRequester={!isRequester} />
      )}
    </div>
  )
}

function Results({ data, showRequester }: { data: TicketPage; showRequester: boolean }) {
  const pages = Math.ceil(data.totalCount / data.pageSize)

  return (
    <>
      {data.items.length === 0 ? (
        <p className="card">This page has no tickets.</p>
      ) : (
        <ul className="card divide-line divide-y !py-1">
          {data.items.map((ticket) => (
            <Row key={ticket.id} ticket={ticket} showRequester={showRequester} />
          ))}
        </ul>
      )}
      <nav aria-label="Pagination" className="flex flex-wrap items-center gap-3 text-sm">
        <p className="text-muted mr-auto">
          {`${data.totalCount} ${data.totalCount === 1 ? 'ticket' : 'tickets'} · Page ${data.page} of ${pages}`}
        </p>
        {data.page > 1 && (
          <Link className="button" to={`/tickets?page=${Math.min(data.page - 1, pages)}`}>
            Previous
          </Link>
        )}
        {data.page < pages && (
          <Link className="button" to={`/tickets?page=${data.page + 1}`}>
            Next
          </Link>
        )}
      </nav>
    </>
  )
}

function Row({ ticket, showRequester }: { ticket: TicketSummary; showRequester: boolean }) {
  return (
    <li className="space-y-1 py-3">
      <Link className="text-accent font-medium break-words underline" to={`/tickets/${ticket.id}`}>
        {`#${ticket.number} ${ticket.title}`}
      </Link>
      <div className="flex flex-wrap items-center gap-2">
        <StatusBadge status={ticket.status} />
        <PriorityBadge priority={ticket.priority} />
        <span className="text-muted text-sm break-words">
          {ticket.categoryName}
          {showRequester && ` · ${ticket.requesterName}`}
          {` · ${ticket.assigneeName ? `Assigned to ${ticket.assigneeName}` : 'Unassigned'}`} · <DateTime value={ticket.createdAt} />
        </span>
      </div>
    </li>
  )
}
