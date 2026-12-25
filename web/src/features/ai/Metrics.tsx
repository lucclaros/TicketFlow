import type { ReactNode } from 'react'
import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { DateTime } from '../tickets/TicketBadges'
import { formatCost, kindNames, type RunKind } from './run'

type AiMetrics = {
  since: string
  kinds: {
    kind: RunKind
    unfinished: number
    succeeded: number
    failed: number
    p50Ms: number | null
    p95Ms: number | null
  }[]
  abstained: number
  proposals: { pending: number; executed: number; rejected: number; stale: number; expired: number }
  models: {
    provider: string
    model: string
    calls: number
    failedCalls: number
    inputTokens: number
    outputTokens: number
    cost: number
  }[]
  simulatedRuns: number
}

const number = new Intl.NumberFormat('en-US')
const seconds = (ms: number | null) => (ms === null ? '–' : `${(ms / 1000).toFixed(1)} s`)

/** What the AI did in the last 30 days, added up over everyone. */
export function Metrics() {
  const { data, loading, retry } = useResource<AiMetrics>('/api/ai/metrics')

  return (
    <section aria-labelledby="metrics-title" className="card space-y-4">
      <h2 id="metrics-title" className="text-lg font-semibold">
        The last 30 days
      </h2>
      {loading ? (
        <Loading label="Loading the numbers…" />
      ) : !data ? (
        <LoadError message="The numbers could not be loaded." onRetry={retry} />
      ) : (
        <>
          <p className="text-muted text-sm">
            {'Everyone’s runs, from '}
            <DateTime value={data.since} />
            {', in your time zone, until now.'}
          </p>
          <Numbers metrics={data} />
        </>
      )}
    </section>
  )
}

function Numbers({ metrics }: { metrics: AiMetrics }) {
  const { kinds, abstained, proposals, models, simulatedRuns } = metrics
  if (kinds.every((kind) => kind.unfinished + kind.succeeded + kind.failed === 0)) {
    return <p>No AI runs in the last 30 days, so there is nothing to measure.</p>
  }

  const answered = kinds.find((kind) => kind.kind === 'Answer')?.succeeded ?? 0
  const decisions = [
    ['Approved', proposals.executed],
    ['Rejected', proposals.rejected],
    ['Waiting', proposals.pending],
    ['Out of date', proposals.stale],
    ['Expired', proposals.expired],
  ] as const
  const proposed = decisions.reduce((sum, [, count]) => sum + count, 0)

  return (
    <>
      {simulatedRuns > 0 && (
        <p className="border-danger rounded-lg border p-3 text-sm">
          {`Includes ${number.format(simulatedRuns)} simulated ${simulatedRuns === 1 ? 'run' : 'runs'}, from the fake provider that tests use. Their times and tokens say nothing about a real model.`}
        </p>
      )}
      <Table
        caption="Runs"
        columns={['Kind', 'Finished', 'Failed', 'In progress', 'Median time', '95% within']}
        rows={kinds.map((kind) => [
          kindNames[kind.kind],
          number.format(kind.succeeded),
          number.format(kind.failed),
          number.format(kind.unfinished),
          seconds(kind.p50Ms),
          seconds(kind.p95Ms),
        ])}
        note="Times are of the runs that finished, without their wait in the queue. With few runs, they say little."
      />
      <div className="text-sm">
        <h3 className="font-semibold">Questions without an answer in the sources</h3>
        <p>
          {answered === 0
            ? 'No question has been answered yet.'
            : `${number.format(abstained)} of ${number.format(answered)} (${Math.round((abstained / answered) * 100)}%)`}
        </p>
      </div>
      <div className="text-sm">
        <h3 className="font-semibold">Actions that the agent proposed</h3>
        <p className="text-muted text-xs">
          Only a person’s refusal counts as rejected, not a proposal that got old.
        </p>
        {proposed === 0 ? (
          <p>None yet.</p>
        ) : (
          <dl className="mt-1 flex flex-wrap gap-x-6 gap-y-2">
            {decisions.map(([label, count]) => (
              <div key={label}>
                <dt className="text-muted">{label}</dt>
                <dd className="text-xl font-semibold">{number.format(count)}</dd>
              </div>
            ))}
          </dl>
        )}
      </div>
      {models.length > 0 && (
        <Table
          caption="Models"
          columns={['Model', 'Calls', 'Failed calls', 'Tokens read', 'Tokens written', 'Cost']}
          rows={models.map((model) => [
            `${model.model} (${model.provider})`,
            number.format(model.calls),
            number.format(model.failedCalls),
            number.format(model.inputTokens),
            number.format(model.outputTokens),
            formatCost(model.cost),
          ])}
        />
      )}
    </>
  )
}

/** The first column names the row. A narrow screen scrolls the table, not the page. */
function Table({
  caption,
  columns,
  rows,
  note,
}: {
  caption: string
  columns: string[]
  rows: string[][]
  note?: ReactNode
}) {
  return (
    <div>
      {/* Focusable, so the keyboard can scroll it. */}
      <div className="overflow-x-auto" role="region" aria-label={caption} tabIndex={0}>
        <table className="w-full text-sm">
          <caption className="text-left font-semibold">{caption}</caption>
          <thead>
            <tr className="border-line border-b">
              {columns.map((column, index) => (
                <th
                  key={column}
                  scope="col"
                  className={`text-muted py-1.5 pr-4 font-medium ${index === 0 ? 'text-left' : 'text-right'}`}
                >
                  {column}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map(([name, ...values]) => (
              <tr key={name} className="border-line border-b last:border-0">
                <th scope="row" className="py-1.5 pr-4 text-left font-medium">
                  {name}
                </th>
                {values.map((value, index) => (
                  <td key={columns[index + 1]} className="py-1.5 pr-4 text-right whitespace-nowrap tabular-nums">
                    {value}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {note && <p className="text-muted mt-1 text-xs">{note}</p>}
    </div>
  )
}
