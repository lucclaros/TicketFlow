import { useState } from 'react'
import { Link } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { DateTime } from '../tickets/TicketBadges'
import { titleOf, type Proposal } from './proposal'
import type { Run, RunKind, RunStatus, RunStep, RunSummary, RunUsage } from './run'
import { Trace } from './Trace'

const kindNames: Record<RunKind, string> = {
  Analyze: 'Analysis',
  Answer: 'Question',
  Triage: 'Agent',
}

const statusNames: Record<RunStatus, string> = {
  Queued: 'Waiting',
  Running: 'Working',
  Succeeded: 'Finished',
  Failed: 'Failed',
}

const decisions: Record<Proposal['status'], string> = {
  Pending: 'waiting for a decision',
  Executed: 'approved',
  Rejected: 'rejected',
  Stale: 'out of date',
  Expired: 'expired',
}

type RunDetails = Run & { steps: RunStep[]; usage: RunUsage; proposals: Proposal[] }

/** Runs, newest first. Each one opens to show what it did. */
export function RunHistory({ runs, withTicket }: { runs: RunSummary[]; withTicket?: boolean }) {
  return (
    <ul className="space-y-2">
      {runs.map((run) => (
        <Entry key={`${run.id}-${run.status}`} run={run} withTicket={withTicket} />
      ))}
    </ul>
  )
}

function Entry({ run, withTicket }: { run: RunSummary; withTicket?: boolean }) {
  // Read each time somebody opens it: its proposals may have been decided since.
  const [opened, setOpened] = useState(false)

  return (
    <li className="border-line rounded-lg border p-3 text-sm">
      <details onToggle={(event) => setOpened(event.currentTarget.open)}>
        <summary className="cursor-pointer break-words">
          <span className="font-medium">{kindNames[run.kind]}</span>
          {` · ${statusNames[run.status]} · ${run.requestedByName} · `}
          <DateTime value={run.createdAt} />
        </summary>
        {opened && <Details id={run.id} />}
      </details>
      {run.question && <p className="text-muted mt-1 break-words">{run.question}</p>}
      {withTicket && run.ticketId && (
        <Link className="text-accent mt-1 inline-block underline" to={`/tickets/${run.ticketId}`}>
          {`Ticket #${run.ticketNumber}`}
        </Link>
      )}
    </li>
  )
}

function Details({ id }: { id: string }) {
  const { data, loading, retry } = useResource<RunDetails>(`/api/ai/runs/${id}`)

  if (loading) return <Loading label="Loading the run…" />
  if (!data) return <LoadError message="The run could not be loaded." onRetry={retry} />

  return (
    <div className="mt-2 space-y-2">
      {data.error && <p>{data.error}</p>}
      {data.proposals.length > 0 && (
        <ul className="list-disc space-y-1 pl-5">
          {data.proposals.map((proposal) => (
            <li key={proposal.id} className="break-words">
              {`${titleOf(proposal)}: ${decisions[proposal.status]}`}
            </li>
          ))}
        </ul>
      )}
      <Trace steps={data.steps} usage={data.usage} />
    </div>
  )
}
