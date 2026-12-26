import { useEffect } from 'react'
import { LoadError } from '../../components/LoadState'
import type { useResource } from '../../lib/useResource'
import { DateTime } from './TicketBadges'

type Notification = {
  status: 'Queued' | 'Sent' | 'Failed' | 'Demo' | 'Unconfirmed'
  channel: 'Slack' | 'Discord'
  text: string
  attempts: number
  nextAttemptAt: string | null
  /** Why the last attempt failed. */
  error: string | null
  /** Only for one that the channel confirmed. */
  sentAt: string | null
  mayBeRepeated: boolean
}

/** Where approving an escalation announces it now. */
export type Announcement = { channel: Notification['channel']; demo: boolean }

/** `next` is null when notifications are off. */
export type NotificationOfTicket = { notification: Notification | null; next: Announcement | null }

/** Whether the team heard of the ticket's last escalation, for support staff. Most tickets have none. */
export function EscalationNotification({
  notification,
}: {
  notification: ReturnType<typeof useResource<NotificationOfTicket>>
}) {
  const { data, error, retry, reload } = notification
  const shown = data?.notification
  const wait = shown?.status === 'Queued' ? (shown.error === null ? 2_000 : 15_000) : undefined

  useEffect(() => {
    if (!wait) return
    const timer = setInterval(() => void reload(), wait)
    return () => clearInterval(timer)
  }, [wait, reload])

  if (!shown && error === undefined) return null

  return (
    <section aria-labelledby="notification-heading" className="card space-y-3">
      <h2 id="notification-heading" className="text-lg font-semibold">
        Escalation notification
      </h2>
      {!shown ? (
        <LoadError message="The escalation notification could not be loaded." onRetry={retry} />
      ) : (
        <>
          <div role="status">
            <State {...shown} />
          </div>
          <details className="text-sm" open={shown.status === 'Demo'}>
            <summary className="cursor-pointer">
              {shown.status === 'Demo' ? 'What would have been sent' : 'The message'}
            </summary>
            <blockquote className="border-line mt-2 border-l-4 pl-3 break-words whitespace-pre-wrap">
              {shown.text}
            </blockquote>
          </details>
        </>
      )}
    </section>
  )
}

function State({ status, channel, error, nextAttemptAt, sentAt, mayBeRepeated }: Notification) {
  switch (status) {
    case 'Sent':
      return (
        <p className="text-sm break-words">
          {`Sent to ${channel}, `}
          <DateTime value={sentAt!} />
          {mayBeRepeated && '. It may be there more than once: an earlier attempt had no clear answer.'}
        </p>
      )
    case 'Demo':
      return (
        <p className="border-danger rounded-lg border p-3 text-sm">
          {`Demo: nothing was sent to ${channel}, and nobody was told.`}
        </p>
      )
    case 'Unconfirmed':
      return (
        <p className="border-danger text-danger rounded-lg border p-3 text-sm break-words">
          {`It may not have arrived on ${channel}. ${error} Tell the team yourself.`}
        </p>
      )
    case 'Failed':
      return (
        <p className="border-danger text-danger rounded-lg border p-3 text-sm break-words">
          {`It was not sent to ${channel}. ${error} Tell the team yourself.`}
        </p>
      )
    case 'Queued':
      return error ? (
        <p className="text-sm break-words">
          {`Not confirmed by ${channel} yet. ${error}`}
          {nextAttemptAt && (
            <>
              {' Next attempt: '}
              <DateTime value={nextAttemptAt} />
            </>
          )}
        </p>
      ) : (
        <p className="text-sm">{`Being sent to ${channel}…`}</p>
      )
  }
}
