import { useEffect, useRef } from 'react'
import { Link, Navigate, useLocation, useNavigate, useSearchParams } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import {
  apiPath,
  assignments,
  isFiltered,
  listPath,
  parseListQuery,
  type Assignment,
  type ListQuery,
} from './listQuery'
import type { TicketPage, TicketSummary } from './ticket'
import { DateTime, PriorityBadge, StatusBadge } from './TicketBadges'
import { TicketFilters } from './TicketFilters'

const viewTitles: Record<Assignment, string> = {
  All: 'All tickets',
  Mine: 'My tickets',
  Unassigned: 'Unassigned tickets',
}

const emptyViews: Record<Assignment, string> = {
  All: 'There are no tickets yet.',
  Mine: 'No tickets are assigned to you.',
  Unassigned: 'There are no unassigned tickets.',
}

export function TicketListPage() {
  const session = useSession()
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const staff = session.status === 'authenticated' && session.user.role !== 'Requester'
  const query = parseListQuery(params, staff)
  const { loading, data, retry } = useResource<TicketPage>(apiPath(query))

  const apply = (next: ListQuery) => {
    const path = listPath(next)
    // Applying what is already shown adds nothing to the history.
    void navigate(path, { replace: path === listPath(query) })
  }

  const pages = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1
  // A page past the end, from an old link or because tickets moved, goes to the last one. It takes
  // the place of the wrong address, so Back does not return to it.
  if (data && query.page > pages) {
    return <Navigate to={listPath({ ...query, page: pages })} replace />
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">
          {staff ? viewTitles[query.assignment] : 'Your tickets'}
        </h1>
        {!staff && (
          <Link className="button button-primary" to="/tickets/new">
            New ticket
          </Link>
        )}
      </div>

      {staff && <Views query={query} />}
      <TicketFilters
        query={query}
        staff={staff}
        onApply={apply}
        listFailed={!loading && !data}
      />

      {loading ? (
        <Loading label="Loading tickets…" />
      ) : !data ? (
        <LoadError message="The tickets could not be loaded." onRetry={retry} />
      ) : data.totalCount === 0 ? (
        <p role="status" className="card">
          {isFiltered(query, staff)
            ? 'No tickets match your search and filters.'
            : staff
              ? emptyViews[query.assignment]
              : 'You have not created any tickets yet.'}
        </p>
      ) : (
        <Results data={data} pages={pages} query={query} showRequester={staff} />
      )}
    </div>
  )
}

/** The queues of support staff. Changing view keeps the search, the filters and the order. */
function Views({ query }: { query: ListQuery }) {
  return (
    <nav aria-label="Views" className="flex flex-wrap gap-2">
      {assignments.map((assignment) => (
        <Link
          key={assignment}
          to={listPath({ ...query, assignment, page: 1 })}
          aria-current={query.assignment === assignment ? 'page' : undefined}
          className="button aria-[current=page]:border-accent aria-[current=page]:border-2"
        >
          {assignment}
        </Link>
      ))}
    </nav>
  )
}

type ResultsProps = {
  data: TicketPage
  pages: number
  query: ListQuery
  showRequester: boolean
}

function Results({ data, pages, query, showRequester }: ResultsProps) {
  const location = useLocation()
  const paged = (location.state as { paged?: boolean } | null)?.paged
  const count = useRef<HTMLParagraphElement>(null)

  // The pagination links are replaced while the next page loads: continue from the new results.
  useEffect(() => {
    if (paged) count.current?.focus()
  }, [paged])

  return (
    <>
      <p ref={count} tabIndex={-1} role="status" className="text-muted text-sm">
        {`${data.totalCount} ${data.totalCount === 1 ? 'ticket' : 'tickets'} · Page ${data.page} of ${pages}`}
      </p>
      {data.items.length === 0 ? (
        <p className="card">This page has no tickets.</p>
      ) : (
        <ul className="card divide-line divide-y !py-1">
          {data.items.map((ticket) => (
            <Row
              key={ticket.id}
              ticket={ticket}
              showRequester={showRequester}
              list={location.search}
            />
          ))}
        </ul>
      )}
      {pages > 1 && (
        <nav aria-label="Pagination" className="flex flex-wrap justify-end gap-3">
          {data.page > 1 && (
            <Link
              className="button"
              to={listPath({ ...query, page: data.page - 1 })}
              state={{ paged: true }}
            >
              Previous
            </Link>
          )}
          {data.page < pages && (
            <Link
              className="button"
              to={listPath({ ...query, page: data.page + 1 })}
              state={{ paged: true }}
            >
              Next
            </Link>
          )}
        </nav>
      )}
    </>
  )
}

type RowProps = {
  ticket: TicketSummary
  showRequester: boolean
  /** The query of the list, so that the ticket's page can lead back to it. */
  list: string
}

function Row({ ticket, showRequester, list }: RowProps) {
  return (
    <li className="space-y-1 py-3">
      <Link
        className="text-accent font-medium break-words underline"
        to={`/tickets/${ticket.id}`}
        state={{ list }}
      >
        {`#${ticket.number} ${ticket.title}`}
      </Link>
      <div className="flex flex-wrap items-center gap-2">
        <StatusBadge status={ticket.status} />
        <PriorityBadge priority={ticket.priority} />
        <span className="text-muted text-sm break-words">
          {ticket.categoryName}
          {showRequester && ` · ${ticket.requesterName}`}
          {` · ${ticket.assigneeName ? `Assigned to ${ticket.assigneeName}` : 'Unassigned'}`}
          {' · Created '}
          <DateTime value={ticket.createdAt} />
          {' · Updated '}
          <DateTime value={ticket.updatedAt} />
        </span>
      </div>
    </li>
  )
}
