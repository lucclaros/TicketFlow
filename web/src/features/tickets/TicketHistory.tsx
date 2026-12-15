import { LoadError, Loading } from '../../components/LoadState'
import { statusNames, type HistoryEntry, type Status } from './ticket'
import { DateTime } from './TicketBadges'

type Props = {
  history: { loading: boolean; data?: HistoryEntry[]; error?: unknown; retry: () => void }
}

function describe({ eventType, actorName, oldValue, newValue }: HistoryEntry) {
  switch (eventType) {
    case 'Created':
      return `Created by ${actorName}`
    case 'AssigneeChanged':
      if (!newValue) return `${actorName} removed ${oldValue} as assignee`
      if (!oldValue) return `${actorName} assigned the ticket to ${newValue}`
      return `${actorName} reassigned the ticket from ${oldValue} to ${newValue}`
    case 'CategoryChanged':
      return `${actorName} changed the category from ${oldValue} to ${newValue}`
    case 'PriorityChanged':
      return `${actorName} changed the priority from ${oldValue} to ${newValue}`
    case 'StatusChanged':
      return `${actorName} changed the status from ${statusNames[oldValue as Status]} to ${statusNames[newValue as Status]}`
  }
}

export function TicketHistory({ history }: Props) {
  const { loading, data, error, retry } = history

  return (
    <section aria-labelledby="history-heading" className="space-y-2">
      <h2 id="history-heading" className="text-lg font-semibold">
        History
      </h2>
      {loading ? (
        <Loading label="Loading history…" />
      ) : (
        <>
          {error !== undefined && (
            <LoadError message="The history could not be loaded." onRetry={retry} />
          )}
          {data && (
            <ol className="card space-y-2 text-sm">
              {data.map((entry) => (
                <li key={entry.id} className="break-words">
                  {describe(entry)} · <DateTime value={entry.occurredAt} />
                  {entry.comment && (
                    <blockquote className="border-line text-muted mt-1 border-l-4 pl-3 whitespace-pre-wrap">
                      {entry.comment}
                    </blockquote>
                  )}
                </li>
              ))}
            </ol>
          )}
        </>
      )}
    </section>
  )
}
