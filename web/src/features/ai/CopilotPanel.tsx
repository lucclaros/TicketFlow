import { useRef, useState, type ReactNode } from 'react'
import { isSessionRejection } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import { DateTime } from '../tickets/TicketBadges'
import type { Ticket } from '../tickets/ticket'
import type { Analysis, AnalysisRun, Classification, RunSummary } from './analysis'
import { explainStart, useRun } from './run'
import { SourceList } from './SourceList'

type Props = {
  ticket: Ticket
  /** Fills a form in. The person checks it and sends it, or not (AD-07). */
  onUseClassification: (values: Classification) => void
  onUseDraft: (text: string) => void
}

/** The AI's analysis of a ticket, for support staff. It shows the latest one, whoever asked for it. */
export function CopilotPanel({ ticket, onUseClassification, onUseDraft }: Props) {
  const { write } = useSession()
  const url = `/api/tickets/${ticket.id}/ai/runs`
  const runs = useResource<RunSummary[]>(url)
  const [started, setStarted] = useState<string>()
  const [failure, setFailure] = useState('')
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second click cannot slip in before the screen updates.
  const submitting = useRef(false)

  const id = started ?? runs.data?.find((run) => run.kind === 'Analyze')?.id
  const { run, over, unread, waiting, retry } = useRun<AnalysisRun>(id)

  const analyze = async () => {
    if (submitting.current || waiting) return
    submitting.current = true
    setSending(true)
    setFailure('')
    try {
      setStarted((await write<{ id: string }>(url, { kind: 'Analyze' })).id)
    } catch (refused) {
      // The session notice explains the other case.
      if (!isSessionRejection(refused)) {
        setFailure(explainStart(refused, 'The analysis could not be started. Try again.'))
      }
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  const unlisted = !started && !runs.data && runs.error !== undefined

  return (
    <section aria-labelledby="copilot-heading" className="card space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="copilot-heading" className="text-lg font-semibold">
          AI Copilot
        </h2>
        <button
          type="button"
          className="button"
          disabled={sending || waiting || runs.loading}
          onClick={() => void analyze()}
        >
          {sending || waiting ? 'Analyzing…' : over ? 'Analyze again' : 'Analyze ticket'}
        </button>
      </div>
      <p className="text-muted text-sm">
        An AI model reads the ticket and its conversation, and suggests what to do. It can be wrong,
        and nothing changes until you do it.
      </p>
      {failure && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
          {failure}
        </p>
      )}
      {/* Always present, so that a screen reader announces what appears inside. */}
      <div role="status" className="text-muted text-sm">
        {waiting &&
          (run?.status === 'Running'
            ? 'Analyzing the ticket. This can take a minute.'
            : 'Waiting for the analysis to start.')}
        {over && <span className="sr-only">The analysis is over.</span>}
      </div>
      {(unread || unlisted) && (
        <div className="space-y-3">
          <p role="alert">The analysis could not be loaded.</p>
          <button type="button" className="button" onClick={unread ? retry : runs.retry}>
            Load it again
          </button>
        </div>
      )}
      {run && over && !run.result && <p>{run.error ?? 'The ticket could not be analyzed.'}</p>}
      {run?.result && (
        <Suggestions
          ticket={ticket}
          run={run}
          analysis={run.result}
          onUseClassification={onUseClassification}
          onUseDraft={onUseDraft}
        />
      )}
    </section>
  )
}

type SuggestionsProps = Props & { run: AnalysisRun; analysis: Analysis }

function Suggestions({ ticket, run, analysis, onUseClassification, onUseDraft }: SuggestionsProps) {
  const { intent, category, priority, escalation, draftReply } = analysis
  const missing = analysis.missingInformation ?? []
  const steps = analysis.resolutionSteps ?? []
  const sources = analysis.sources ?? []
  const numberOf = (chunk: string) => sources.findIndex((source) => source.chunkId === chunk) + 1
  const unchanged = category === ticket.category.name && priority === ticket.priority

  return (
    <div className="space-y-4">
      <p className="text-muted text-sm">
        Asked by {run.requestedByName}, <DateTime value={run.createdAt} />
      </p>
      {new Date(ticket.updatedAt) > new Date(run.createdAt) && (
        <p className="border-line rounded-lg border p-3 text-sm">
          The ticket has changed since this analysis.
        </p>
      )}

      <Part title="Summary">
        <p className="break-words whitespace-pre-wrap">{analysis.summary}</p>
        {intent && (
          <p className="break-words">
            <span className="text-muted">What they want: </span>
            {intent}
          </p>
        )}
      </Part>

      {escalation?.needed && (
        <Part title="Escalate">
          <p className="break-words">{escalation.reason}</p>
        </Part>
      )}

      {category && priority && (
        <Part title="Classification">
          <p>{`${category}, ${priority} priority`}</p>
          {unchanged ? (
            <p className="text-muted text-sm">The ticket already has it.</p>
          ) : (
            ticket.actions.classify && (
              <button
                type="button"
                className="button"
                onClick={() => onUseClassification({ category, priority })}
              >
                Fill in the classification
              </button>
            )
          )}
        </Part>
      )}

      {missing.length > 0 && (
        <Part title="Missing information">
          <ul className="list-disc space-y-1 pl-5">
            {missing.map((item, index) => (
              <li key={index} className="break-words">
                {item}
              </li>
            ))}
          </ul>
        </Part>
      )}

      {steps.length > 0 && (
        <Part title="Suggested steps">
          <ol className="list-decimal space-y-1 pl-5">
            {steps.map((step, index) => (
              <li key={index} className="break-words">
                {step.text}{' '}
                <span className="text-muted text-sm">
                  {step.citations.length > 0
                    ? step.citations.map((chunk) => `[${numberOf(chunk)}]`).join(' ')
                    : '(no source)'}
                </span>
              </li>
            ))}
          </ol>
        </Part>
      )}

      {sources.length > 0 && (
        <Part title="Sources">
          <SourceList sources={sources} />
        </Part>
      )}

      {draftReply !== undefined && (
        <Part title="Draft reply">
          {draftReply === null ? (
            <p>
              Left out: the model kept asking for, or sending, a password or a sign-in code. Support
              never needs one.
            </p>
          ) : (
            <>
              {analysis.readStaffDocuments && (
                <p className="border-danger rounded-lg border p-3 text-sm">
                  The model read documents that only staff may see. Check that the draft repeats
                  nothing from them.
                </p>
              )}
              <blockquote className="border-line border-l-4 pl-3 break-words whitespace-pre-wrap">
                {draftReply}
              </blockquote>
              {ticket.actions.comment && (
                <button type="button" className="button" onClick={() => onUseDraft(draftReply)}>
                  Edit as a comment
                </button>
              )}
            </>
          )}
        </Part>
      )}

      <details className="text-sm">
        <summary className="cursor-pointer">How it was made</summary>
        <ol className="text-muted mt-2 list-decimal space-y-1 pl-5">
          {run.steps.map((step) => (
            <li key={step.ordinal} className="break-words">
              {step.summary}
            </li>
          ))}
        </ol>
      </details>
    </div>
  )
}

function Part({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="space-y-2">
      <h3 className="font-semibold">{title}</h3>
      {children}
    </div>
  )
}
