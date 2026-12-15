import { LoadError, Loading } from '../../components/LoadState'
import { statusNames, type HistoryEntry, type Status, type TicketComment } from './ticket'
import { DateTime } from './TicketBadges'

type Resource<T> = {
  loading: boolean
  data?: T
  error?: unknown
  reload: () => Promise<boolean>
}

type Props = {
  history: Resource<HistoryEntry[]>
  comments: Resource<TicketComment[]>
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

type Item = { key: string; at: string; entry?: HistoryEntry; comment?: TicketComment }

/** A form of an ISO date that sorts as text without losing the microseconds. */
const sortable = (date: string) =>
  date.replace(/(?:\.(\d+))?(?:Z|\+00:00)$/, (_, fraction = '') => `.${fraction.padEnd(7, '0')}`)

/**
 * One list of what happened and what was said. A comment written with a change belongs to that
 * entry, so it is not listed again on its own.
 */
function merge(history: HistoryEntry[], comments: TicketComment[]): Item[] {
  const byId = new Map(comments.map((comment) => [comment.id, comment]))
  const attached = new Set(history.map((entry) => entry.commentId))
  const items: Item[] = [
    ...history.map((entry) => ({
      key: entry.id,
      at: sortable(entry.occurredAt),
      entry,
      comment: entry.commentId ? byId.get(entry.commentId) : undefined,
    })),
    ...comments
      .filter((comment) => !attached.has(comment.id))
      .map((comment) => ({ key: comment.id, at: sortable(comment.createdAt), comment })),
  ]

  // The sort is stable, so items of the same moment keep the order the server gave them.
  return items.sort((a, b) => (a.at < b.at ? -1 : a.at > b.at ? 1 : 0))
}

const author = (comment: TicketComment) =>
  `${comment.authorName} (${comment.byRequester ? 'Requester' : 'Support'})`

function Quote({ children }: { children: string }) {
  return (
    <blockquote className="border-line mt-1 border-l-4 pl-3 whitespace-pre-wrap">{children}</blockquote>
  )
}

function Entry({ entry, comment }: Item) {
  if (!entry) {
    if (!comment) return null
    return (
      <li className="border-accent rounded-lg border p-3 break-words">
        <p>
          <strong>{author(comment)}</strong> commented · <DateTime value={comment.createdAt} />
        </p>
        <Quote>{comment.body}</Quote>
      </li>
    )
  }

  return (
    <li className="text-muted px-3 break-words">
      <p>
        {describe(entry)} · <DateTime value={entry.occurredAt} />
      </p>
      {entry.comment && (
        <div className="text-ink mt-1">
          <p>
            <strong>{comment ? author(comment) : entry.actorName}</strong> wrote:
          </p>
          <Quote>{entry.comment}</Quote>
        </div>
      )}
    </li>
  )
}

export function TicketTimeline({ history, comments }: Props) {
  const loading = history.loading || comments.loading
  const failed = history.error !== undefined || comments.error !== undefined

  return (
    <section aria-labelledby="timeline-heading" className="space-y-2">
      <h2 id="timeline-heading" className="text-lg font-semibold">
        Timeline
      </h2>
      {loading ? (
        <Loading label="Loading the conversation…" />
      ) : (
        <>
          {failed && (
            <LoadError
              message="The conversation could not be loaded."
              onRetry={() => void Promise.all([history.reload(), comments.reload()])}
            />
          )}
          {history.data && (
            <ol className="card space-y-3 text-sm">
              {merge(history.data, comments.data ?? []).map((item) => (
                <Entry {...item} key={item.key} />
              ))}
            </ol>
          )}
          {comments.data?.length === 0 && <p className="text-muted text-sm">No comments yet.</p>}
        </>
      )}
    </section>
  )
}
