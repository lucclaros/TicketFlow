import { Link, Navigate, useLocation, useSearchParams } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import { DateTime } from '../tickets/TicketBadges'
import {
  audienceNames,
  documentStatuses,
  isBeingIndexed,
  passages,
  type DocumentPage,
  type DocumentStatus,
} from './document'
import { DocumentState } from './DocumentState'
import { KnowledgeNav } from './KnowledgeNav'
import { UploadForm } from './UploadForm'
import { usePolling } from './usePolling'

type Query = { status?: DocumentStatus; page: number }

/** Whatever the address says, a query that the API accepts. */
function parse(params: URLSearchParams): Query {
  const page = Number(params.get('page'))
  return {
    status: documentStatuses.find((status) => status === params.get('status')),
    page: Number.isInteger(page) && page >= 1 && page <= 10_000 ? page : 1,
  }
}

function search({ status, page }: Query) {
  const params = new URLSearchParams()
  if (status) params.set('status', status)
  if (page > 1) params.set('page', String(page))
  return params.size > 0 ? `?${params}` : ''
}

/** What the AI can answer from. Support staff read it, and administrators change it. */
export function DocumentsPage() {
  const session = useSession()
  const [params] = useSearchParams()
  const deleted = (useLocation().state as { deleted?: string } | null)?.deleted
  const query = parse(params)
  const { data, loading, reload, retry } = useResource<DocumentPage>(`/api/kb/documents${search(query)}`)
  usePolling(!!data?.items.some(isBeingIndexed), reload)

  const admin = session.status === 'authenticated' && session.user.role === 'Administrator'
  const pages = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1
  if (data && query.page > pages) {
    return <Navigate to={`/knowledge/documents${search({ ...query, page: pages })}`} replace />
  }

  return (
    <div className="space-y-4">
      <h1 className="text-2xl font-semibold">Documents</h1>
      <KnowledgeNav />
      {deleted && (
        <p role="status" className="border-accent rounded-lg border p-3 text-sm break-words">
          {`Deleted: ${deleted}.`}
        </p>
      )}
      {admin && <UploadForm onAdded={reload} />}

      <nav aria-label="Status" className="flex flex-wrap gap-2">
        {[undefined, ...documentStatuses].map((status) => (
          <Link
            key={status ?? 'All'}
            to={`/knowledge/documents${search({ status, page: 1 })}`}
            aria-current={query.status === status ? 'page' : undefined}
            className="button aria-[current=page]:border-accent aria-[current=page]:border-2"
          >
            {status ?? 'All'}
          </Link>
        ))}
      </nav>

      {loading ? (
        <Loading label="Loading the documents…" />
      ) : !data ? (
        <LoadError message="The documents could not be loaded." onRetry={retry} />
      ) : data.totalCount === 0 ? (
        <p className="card">
          {query.status ? 'No document has this status.' : 'The knowledge base has no documents yet.'}
        </p>
      ) : (
        <>
          <p className="text-muted text-sm">
            {`${data.totalCount} ${data.totalCount === 1 ? 'document' : 'documents'} · Page ${data.page} of ${pages}`}
          </p>
          <ul className="card divide-line divide-y !py-1">
            {data.items.map((document) => (
              <li key={document.id} className="space-y-1 py-3">
                <Link
                  className="text-accent font-medium break-words underline"
                  to={`/knowledge/documents/${document.id}`}
                >
                  {document.title}
                </Link>
                <div className="flex flex-wrap items-center gap-2">
                  <DocumentState document={document} />
                  <span className="text-muted text-sm">
                    {`${audienceNames[document.audience]} · ${passages(document.chunkCount)} · Added `}
                    <DateTime value={document.createdAt} />
                  </span>
                </div>
                {document.error && <p className="text-danger text-sm break-words">{document.error}</p>}
              </li>
            ))}
          </ul>
          {pages > 1 && (
            <nav aria-label="Pagination" className="flex flex-wrap justify-end gap-3">
              {data.page > 1 && (
                <Link className="button" to={`/knowledge/documents${search({ ...query, page: data.page - 1 })}`}>
                  Previous
                </Link>
              )}
              {data.page < pages && (
                <Link className="button" to={`/knowledge/documents${search({ ...query, page: data.page + 1 })}`}>
                  Next
                </Link>
              )}
            </nav>
          )}
        </>
      )}
    </div>
  )
}
