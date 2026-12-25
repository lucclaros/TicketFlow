import { Link } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { StatusBadge } from './TicketBadges'
import type { Status } from './ticket'

type Similar = {
  /** False while the ticket waits to be compared. */
  ready: boolean
  items: {
    id: string
    number: number
    title: string
    status: Status
    categoryName: string
  }[]
}

/** Other tickets about the same thing, for support staff. Whoever solved one may know the answer. */
export function SimilarTickets({ ticketId }: { ticketId: string }) {
  const similar = useResource<Similar>(`/api/tickets/${ticketId}/similar`)

  return (
    <section aria-labelledby="similar-heading" className="card space-y-3">
      <h2 id="similar-heading" className="text-lg font-semibold">
        Similar tickets
      </h2>
      {similar.loading ? (
        <Loading label="Looking for similar tickets…" />
      ) : !similar.data ? (
        <LoadError message="Similar tickets could not be loaded." onRetry={similar.retry} />
      ) : !similar.data.ready ? (
        <p className="text-muted text-sm">This ticket has not been compared with the others yet.</p>
      ) : similar.data.items.length === 0 ? (
        <p className="text-muted text-sm">No other ticket is similar enough.</p>
      ) : (
        <ul className="space-y-3">
          {similar.data.items.map((item) => (
            <li key={item.id} className="flex flex-wrap items-center gap-x-3 gap-y-1">
              <Link className="text-accent min-w-0 break-words underline" to={`/tickets/${item.id}`}>
                {`#${item.number} ${item.title}`}
              </Link>
              <StatusBadge status={item.status} />
              <span className="text-muted text-sm">{item.categoryName}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
