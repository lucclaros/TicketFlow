import { useEffect, useRef, useState, type ComponentProps } from 'react'
import { Link, useLocation, useParams } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { ApiError } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { AgentPanel } from '../ai/AgentPanel'
import type { Classification, Taken } from '../ai/analysis'
import { CopilotPanel } from '../ai/CopilotPanel'
import type { RunSummary } from '../ai/run'
import { RunHistory } from '../ai/RunHistory'
import { useSession } from '../auth/sessionContext'
import type { HistoryEntry, InternalNote, Ticket, TicketComment } from './ticket'
import { CommentForm } from './CommentForm'
import { EscalationNotification, type NotificationOfTicket } from './EscalationNotification'
import { GitHubIssue, type IssueOfTicket } from './GitHubIssue'
import { InternalNoteForm } from './InternalNoteForm'
import { SimilarTickets } from './SimilarTickets'
import { TicketArticle } from './TicketArticle'
import { TicketActionsPanel } from './TicketActionsPanel'
import { TicketTimeline } from './TicketTimeline'
import { DateTime, PriorityBadge, StatusBadge } from './TicketBadges'

export function TicketDetailPage() {
  const id = encodeURIComponent(useParams().id ?? '')
  // What was taken from an analysis belongs to one ticket.
  return <TicketDetail key={id} id={id} />
}

function TicketDetail({ id }: { id: string }) {
  const session = useSession()
  const ticket = useResource<Ticket>(`/api/tickets/${id}`)
  const history = useResource<HistoryEntry[]>(`/api/tickets/${id}/history`)
  const comments = useResource<TicketComment[]>(`/api/tickets/${id}/comments`)
  // The queue the ticket was opened from, with its filters and page.
  const list = (useLocation().state as { list?: string } | null)?.list

  const [suggested, setSuggested] = useState<Taken<Classification>>()
  const [draft, setDraft] = useState<Taken<string>>()
  const taken = useRef(0)
  const isStaff = session.status === 'authenticated' && session.user.role !== 'Requester'

  const reloadAll = async () => {
    const results = await Promise.all([ticket.reload(), history.reload(), comments.reload()])
    return results.every(Boolean)
  }

  const show = (updated: Ticket) => {
    ticket.set(updated)
    void history.reload()
    void comments.reload()
  }

  return (
    <div className="space-y-4">
      <Link
        className="text-accent text-sm underline"
        to={`/tickets${list?.startsWith('?') ? list : ''}`}
      >
        Back to tickets
      </Link>
      {ticket.loading ? (
        <Loading label="Loading ticket…" />
      ) : ticket.data ? (
        <>
          {ticket.error !== undefined && (
            <LoadError message="The ticket could not be refreshed." onRetry={ticket.reload} />
          )}
          <Details ticket={ticket.data} />
          <TicketActionsPanel
            key={ticket.data.id}
            ticket={ticket.data}
            suggested={suggested}
            onChanged={show}
            onRefused={reloadAll}
          />
          {isStaff ? (
            <StaffSections
              ticket={ticket.data}
              history={history}
              comments={comments}
              onChanged={show}
              onReload={reloadAll}
              onUseClassification={(value) => setSuggested({ id: ++taken.current, value })}
              onUseDraft={(value) => setDraft({ id: ++taken.current, value })}
            />
          ) : (
            <TicketTimeline history={history} comments={comments} />
          )}
          <CommentForm
            key={`comment-${ticket.data.id}`}
            ticket={ticket.data}
            suggested={draft}
            onPosted={show}
            onReload={reloadAll}
          />
        </>
      ) : ticket.error instanceof ApiError && ticket.error.status === 404 ? (
        <div className="card">
          <h1 className="text-xl font-semibold">Ticket not found</h1>
          <p className="text-muted mt-1">It does not exist or you do not have access to it.</p>
        </div>
      ) : (
        <LoadError message="The ticket could not be loaded." onRetry={ticket.retry} />
      )}
    </div>
  )
}

type StaffProps = Pick<ComponentProps<typeof TicketTimeline>, 'history' | 'comments'> &
  Pick<ComponentProps<typeof CopilotPanel>, 'ticket' | 'onUseClassification' | 'onUseDraft'> & {
    onChanged: (ticket: Ticket) => void
    onReload: () => Promise<boolean>
  }

/** On their own, so that a requester's page never asks for notes or AI runs. */
function StaffSections({ ticket, history, comments, onChanged, onReload, ...use }: StaffProps) {
  const notes = useResource<InternalNote[]>(`/api/tickets/${ticket.id}/internal-notes`)
  const runs = useResource<RunSummary[]>(`/api/tickets/${ticket.id}/ai/runs`)
  const issue = useResource<IssueOfTicket>(`/api/tickets/${ticket.id}/github-issue`)
  const notification = useResource<NotificationOfTicket>(`/api/tickets/${ticket.id}/escalation-notification`)

  return (
    <>
      <CopilotPanel ticket={ticket} runs={runs} {...use} />
      <AgentPanel
        ticket={ticket}
        runs={runs}
        announcement={notification.data?.next}
        onApproved={(updated) => {
          onChanged(updated)
          void notes.reload()
          void issue.reload()
          void notification.reload()
        }}
        onRefused={onReload}
      />
      <EscalationNotification notification={notification} />
      <GitHubIssue issue={issue} />
      {runs.data && runs.data.length > 0 && (
        <details className="card">
          <summary className="cursor-pointer font-semibold">AI runs on this ticket</summary>
          <div className="mt-3">
            <RunHistory runs={runs.data} />
          </div>
        </details>
      )}
      <SimilarTickets ticketId={ticket.id} />
      <TicketTimeline history={history} comments={comments} notes={notes} />
      <InternalNoteForm ticketId={ticket.id} onSaved={() => void notes.reload()} />
      <TicketArticle ticket={ticket} />
    </>
  )
}

function Details({ ticket }: { ticket: Ticket }) {
  const created = (useLocation().state as { created?: boolean } | null)?.created
  const heading = useRef<HTMLHeadingElement>(null)

  // After submitting the form, continue from the new ticket instead of the top of the page.
  useEffect(() => {
    if (created) heading.current?.focus()
  }, [created])

  return (
    <article className="card space-y-4">
      {created && (
        <p role="status" className="border-accent rounded-lg border p-3 text-sm">
          {`Ticket #${ticket.number} created.`}
        </p>
      )}
      <h1 ref={heading} tabIndex={-1} className="text-2xl font-semibold break-words">
        {`#${ticket.number} ${ticket.title}`}
      </h1>
      <div className="flex flex-wrap gap-2">
        <StatusBadge status={ticket.status} />
        <PriorityBadge priority={ticket.priority} />
      </div>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt className="text-muted">Category</dt>
        <dd>{ticket.category.name}</dd>
        <dt className="text-muted">Requester</dt>
        <dd className="break-words">{ticket.requesterName}</dd>
        <dt className="text-muted">Assignee</dt>
        <dd className="break-words">{ticket.assigneeName ?? 'Unassigned'}</dd>
        <dt className="text-muted">Created</dt>
        <dd>
          <DateTime value={ticket.createdAt} />
        </dd>
      </dl>
      <p className="break-words whitespace-pre-wrap">{ticket.description}</p>
    </article>
  )
}
