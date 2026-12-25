import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { Metrics } from './Metrics'
import type { RunSummary } from './run'
import { RunHistory } from './RunHistory'

/** The numbers of the AI, the latest runs of every ticket, and the person's own questions. For support staff. */
export function RunsPage() {
  const { data, loading, error, retry } = useResource<RunSummary[]>('/api/ai/runs')

  return (
    <section className="space-y-4">
      <h1 className="text-2xl font-semibold">AI runs</h1>
      <Metrics />
      <h2 className="text-lg font-semibold">Latest runs</h2>
      <p className="text-muted text-sm">
        The latest 50: what the AI did on tickets, whoever asked, and your own questions to the
        knowledge base.
      </p>
      {loading && <Loading label="Loading the runs…" />}
      {error !== undefined && !data && (
        <LoadError message="The runs could not be loaded." onRetry={retry} />
      )}
      {data?.length === 0 && <p>The AI has not been used yet.</p>}
      {data && data.length > 0 && <RunHistory runs={data} withTicket />}
    </section>
  )
}
