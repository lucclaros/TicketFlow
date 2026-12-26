import { useEffect, useRef, useState } from 'react'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useSession } from '../auth/sessionContext'
import { DateTime } from '../tickets/TicketBadges'
import type { Ticket } from '../tickets/ticket'
import { Part } from './Part'
import { approvedMessage, limitNames, titleOf, type Proposal, type TriageRun } from './proposal'
import type { Announcement } from '../tickets/EscalationNotification'
import { IssueText } from '../tickets/GitHubIssue'
import { ReadWarning } from './ReadWarning'
import { useTicketRun, type RunList } from './run'
import { SourceList } from './SourceList'
import { Trace } from './Trace'

type Props = {
  ticket: Ticket
  runs: RunList
  /** Where approving an escalation announces it. Undefined until it is known, and null when nothing is sent. */
  announcement: Announcement | null | undefined
  /** Shows the ticket that an approval left. */
  onApproved: (ticket: Ticket) => void
  /** Reloads the ticket after a refused decision. Resolves to false if that failed. */
  onRefused: () => Promise<boolean>
}

type Decision = 'approve' | 'reject'

function explain(error: unknown) {
  if (error instanceof ApiError) {
    switch (error.code) {
      case 'proposal_stale':
        return 'Nothing was done: the ticket changed after the agent read it. Ask the agent again.'
      case 'proposal_expired':
        return 'Nothing was done: nobody decided on this proposal in time. Ask the agent again.'
      case 'proposal_decided':
        return 'Someone had already decided on this proposal. You changed nothing.'
      case 'proposal_not_possible':
        return `Nothing was done, and the proposal is still waiting. ${error.message}`
      case 'action_not_allowed':
        return `You cannot do this, so the proposal is still waiting for someone who can. ${error.message}`
      case 'proposal_not_found':
        return 'This proposal does not exist any more.'
    }
  }
  return 'The decision could not be confirmed. Check the ticket before trying again.'
}

/** An agent that proposes actions on a ticket, for support staff to approve or reject (AD-07). */
export function AgentPanel({ ticket, runs, announcement, onApproved, onRefused }: Props) {
  const { write } = useSession()
  const { run, over, waiting, unread, retry, refresh, start, busy, disabled, failure } =
    useTicketRun<TriageRun>(ticket.id, 'Triage', runs, 'The agent could not be started. Try again.')
  const [deciding, setDeciding] = useState(false)
  // Set at once, unlike state, so a double click sends one decision.
  const submitting = useRef(false)
  const [outcome, setOutcome] = useState<{ failed: boolean; message: string }>()
  const message = useRef<HTMLParagraphElement>(null)

  // The buttons are gone after a decision, so keyboard users continue from its outcome.
  useEffect(() => {
    if (outcome) message.current?.focus()
  }, [outcome])

  // Any change of the ticket can make the proposals stale, and the server knows.
  const version = useRef(ticket.version)
  useEffect(() => {
    if (version.current === ticket.version) return
    version.current = ticket.version
    if (over) void refresh()
  }, [ticket.version, over, refresh])

  const decide = async (proposal: Proposal, decision: Decision) => {
    if (submitting.current) return
    submitting.current = true
    setDeciding(true)
    setOutcome(undefined)
    try {
      const answer = await write<{ ticket?: Ticket }>(
        `/api/ai/proposals/${proposal.id}/${decision}`,
        {},
      )
      if (answer.ticket) onApproved(answer.ticket)
      await refresh()
      const message =
        decision === 'approve' ? approvedMessage(proposal) : `Rejected: ${titleOf(proposal)}.`
      setOutcome({ failed: false, message })
    } catch (error) {
      // The session notice explains the other case.
      if (!isSessionRejection(error)) {
        const [reloaded, read] = await Promise.all([onRefused(), refresh()])
        const stale = reloaded && read ? '' : ' The page could not be updated: reload it.'
        setOutcome({ failed: true, message: explain(error) + stale })
      }
    } finally {
      submitting.current = false
      setDeciding(false)
    }
  }

  const ask = () => {
    setOutcome(undefined)
    void start()
  }

  return (
    <section aria-labelledby="agent-heading" className="card space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="agent-heading" className="text-lg font-semibold">
          AI agent
        </h2>
        <button type="button" className="button" disabled={disabled || deciding} onClick={ask}>
          {busy ? 'Working…' : over ? 'Ask the agent again' : 'Ask the agent'}
        </button>
      </div>
      <p className="text-muted text-sm">
        An AI model looks things up and proposes actions on this ticket. Each one waits for a person,
        and approving it does it in your name.
      </p>
      {failure && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
          {failure}
        </p>
      )}
      {outcome && (
        <p
          ref={message}
          tabIndex={-1}
          role={outcome.failed ? 'alert' : 'status'}
          className={`rounded-lg border p-3 text-sm break-words ${outcome.failed ? 'border-danger text-danger' : 'border-accent'}`}
        >
          {outcome.message}
        </p>
      )}
      {/* Always present, so that a screen reader announces what appears inside. */}
      <div role="status" className="text-muted text-sm">
        {waiting &&
          (run?.status === 'Running'
            ? 'The agent is working. This can take a minute.'
            : 'Waiting for the agent to start.')}
        {over && <span className="sr-only">The agent is done.</span>}
      </div>
      {unread && (
        <div className="space-y-3">
          <p role="alert">The agent’s work could not be loaded.</p>
          <button type="button" className="button" onClick={retry}>
            Load it again
          </button>
        </div>
      )}
      {run && over && (
        <p className="text-muted text-sm">
          Asked by {run.requestedByName}, <DateTime value={run.createdAt} />
        </p>
      )}
      {run && over && !run.result && <p>{run.error ?? 'The agent could not finish.'}</p>}
      {run?.result && (
        <>
          {run.result.stopped && (
            <p className="border-danger rounded-lg border p-3 text-sm">
              {`The agent stopped before it finished: ${limitNames[run.result.stopped]}. It may have missed something.`}
            </p>
          )}
          <Part title="Proposed actions">
            {run.proposals.length === 0 ? (
              <p>The agent proposed nothing.</p>
            ) : (
              <ul className="space-y-3">
                {run.proposals.map((proposal) => (
                  <ProposalItem
                    key={proposal.id}
                    proposal={proposal}
                    announcement={announcement}
                    readStaffDocuments={run.result!.readStaffDocuments}
                    readOtherTickets={!!run.result!.readOtherTickets}
                    busy={deciding}
                    onDecide={(decision) => void decide(proposal, decision)}
                  />
                ))}
              </ul>
            )}
          </Part>
          {run.result.summary && (
            <Part title="In the agent’s words">
              <p className="text-muted text-sm">
                It can be wrong about what it did. Only the actions listed above were proposed.
              </p>
              <blockquote className="border-line border-l-4 pl-3 break-words whitespace-pre-wrap">
                {run.result.summary}
              </blockquote>
            </Part>
          )}
          {run.result.sources.length > 0 && (
            <Part title="Articles it read">
              <SourceList sources={run.result.sources} />
            </Part>
          )}
        </>
      )}
      {run && over && (
        <details className="text-sm">
          <summary className="cursor-pointer">What the agent did</summary>
          <Trace steps={run.steps} usage={run.usage} />
        </details>
      )}
    </section>
  )
}

type ItemProps = {
  proposal: Proposal
  announcement: Props['announcement']
  readStaffDocuments: boolean
  readOtherTickets: boolean
  busy: boolean
  onDecide: (decision: Decision) => void
}

function ProposalItem(props: ItemProps) {
  const { proposal, announcement, readStaffDocuments, readOtherTickets, busy, onDecide } = props
  const title = titleOf(proposal)
  const pending = proposal.status === 'Pending'
  const comment = proposal.kind === 'Status' ? proposal.payload.comment : undefined

  return (
    <li className="border-line space-y-2 rounded-lg border p-3">
      <h4 className="font-medium break-words">{title}</h4>
      {comment && (
        <>
          <p className="text-sm">The requester will read this comment:</p>
          <Quote text={comment} />
          {pending && (
            <ReadWarning
              text="comment"
              readStaffDocuments={readStaffDocuments}
              readOtherTickets={readOtherTickets}
            />
          )}
        </>
      )}
      {proposal.kind === 'InternalNote' && <Quote text={proposal.payload.body} />}
      {proposal.kind === 'Escalate' && (
        <>
          <Quote text={proposal.payload.reason} />
          {pending && announcement && (
            <p className="text-sm">
              {announcement.demo
                ? `Demo mode: approving it keeps the message for ${announcement.channel}. Nothing is sent.`
                : `Approving it also announces it on ${announcement.channel}, without this reason.`}
            </p>
          )}
        </>
      )}
      {proposal.kind === 'GitHubIssue' && (
        <>
          <p className="text-sm">
            {proposal.payload.demo
              ? 'Demo mode: approving it only keeps this text. Nothing is sent.'
              : `Approving it sends exactly this text to ${proposal.payload.repository} on GitHub. If the repository is public, anybody can read it.`}
          </p>
          <IssueText {...proposal.payload} />
          {pending && (
            <>
              <p className="border-danger rounded-lg border p-3 text-sm">
                Names, contact details and secrets are replaced by patterns, which can miss some. Read it
                before you approve it, and reject it if something should not leave the company.
              </p>
              <ReadWarning
                text="issue"
                readStaffDocuments={readStaffDocuments}
                readOtherTickets={readOtherTickets}
              />
            </>
          )}
        </>
      )}
      {/* The reason to escalate is already the text of its note. */}
      {proposal.kind !== 'Escalate' && (
        <p className="text-sm break-words">
          <span className="text-muted">Why, says the agent: </span>
          {proposal.rationale}
        </p>
      )}
      {pending ? (
        <div className="flex flex-wrap gap-3">
          <button
            type="button"
            className="button button-primary"
            disabled={busy}
            aria-label={`Approve: ${title}`}
            onClick={() => onDecide('approve')}
          >
            Approve
          </button>
          <button
            type="button"
            className="button"
            disabled={busy}
            aria-label={`Reject: ${title}`}
            onClick={() => onDecide('reject')}
          >
            Reject
          </button>
        </div>
      ) : (
        <p className="text-sm font-medium break-words">
          {proposal.status === 'Stale'
            ? 'Out of date: the ticket changed after the agent read it. Ask the agent again.'
            : proposal.status === 'Expired'
              ? 'Expired: nobody decided in time. Ask the agent again.'
              : `${proposal.status === 'Executed' ? 'Approved' : 'Rejected'} by ${proposal.decidedByName}`}
          {proposal.decidedAt && (
            <>
              , <DateTime value={proposal.decidedAt} />
            </>
          )}
        </p>
      )}
    </li>
  )
}

function Quote({ text }: { text: string }) {
  return (
    <blockquote className="border-line border-l-4 pl-3 text-sm break-words whitespace-pre-wrap">
      {text}
    </blockquote>
  )
}
