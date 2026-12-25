import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { LoadError, Loading } from '../../components/LoadState'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import { DateTime } from '../tickets/TicketBadges'
import {
  audienceNames,
  fileSize,
  isBeingIndexed,
  jobKindNames,
  jobStatusNames,
  passages,
  type DocumentDetail,
  type KbDocument,
} from './document'
import { DocumentState } from './DocumentState'
import { usePolling } from './usePolling'

/** One document: the passages that the AI can find in it, and what the worker did. */
export function DocumentPage() {
  const { id } = useParams()
  const session = useSession()
  const { data, loading, error, reload, retry } = useResource<DocumentDetail>(`/api/kb/documents/${id}`)
  // Deleted by someone else, for example: the data from before is still here.
  const gone = error instanceof ApiError && error.status === 404
  usePolling(!!data && !gone && isBeingIndexed(data.document), reload)
  const admin = session.status === 'authenticated' && session.user.role === 'Administrator'

  return (
    <div className="space-y-4">
      <Link className="text-accent text-sm underline" to="/knowledge/documents">
        Back to documents
      </Link>
      {loading ? (
        <Loading label="Loading the document…" />
      ) : gone ? (
        <p role="alert" className="card">
          This document does not exist. It may have been deleted.
        </p>
      ) : !data ? (
        <LoadError message="The document could not be loaded." onRetry={retry} />
      ) : (
        <>
          <Summary document={data.document} />
          {admin && <Actions document={data.document} reload={reload} />}
          <Passages {...data} />
          <Jobs jobs={data.jobs} />
        </>
      )}
    </div>
  )
}

function Summary({ document }: { document: KbDocument }) {
  return (
    <section className="card space-y-3">
      <h1 className="text-2xl font-semibold break-words">{document.title}</h1>
      <DocumentState document={document} />
      {document.error && <p className="text-danger text-sm break-words">{document.error}</p>}
      {document.status === 'Ready' && document.latestJob?.status === 'Failed' && (
        <p className="border-danger rounded-lg border p-3 text-sm">
          The last indexing failed, so the AI still uses the passages from before it.
        </p>
      )}
      <p className="text-muted text-sm break-words">
        {`${document.fileName}, ${fileSize(document.sizeBytes)} · Added `}
        <DateTime value={document.createdAt} />
      </p>
      <p className="text-sm">{`Who can read it: ${audienceNames[document.audience]}`}</p>
      {document.sourceTicket && (
        <p className="text-sm">
          {'Made from '}
          <Link className="text-accent underline" to={`/tickets/${document.sourceTicket.id}`}>
            {`ticket #${document.sourceTicket.number}`}
          </Link>
        </p>
      )}
    </section>
  )
}

/** Each refusal in words. After any of them, the page shows the document as it is now. */
function explain(error: unknown) {
  if (error instanceof ApiError) {
    if (error.code === 'kb_job_open') return 'It is already waiting to be indexed, or being indexed.'
    if (error.status === 404) return 'The document was already deleted.'
  }
  return 'It could not be done. Try again.'
}

function Actions({ document, reload }: { document: KbDocument; reload: () => Promise<boolean> }) {
  const { write } = useSession()
  const navigate = useNavigate()
  const [confirming, setConfirming] = useState(false)
  const [outcome, setOutcome] = useState<{ failed: boolean; message: string }>()
  const [busy, setBusy] = useState(false)
  // Set at once, unlike state, so a second click cannot slip in before the screen updates.
  const submitting = useRef(false)

  // The button that was pressed disappears: go on from the question, and back from its answer.
  const cancel = useRef<HTMLButtonElement>(null)
  const remove = useRef<HTMLButtonElement>(null)
  const asked = useRef(false)
  useEffect(() => {
    if (confirming) cancel.current?.focus()
    else if (asked.current) remove.current?.focus()
    asked.current = confirming
  }, [confirming])

  // The button that was pressed can be disabled now, which would leave the keyboard nowhere.
  const message = useRef<HTMLParagraphElement>(null)
  useEffect(() => {
    if (outcome) message.current?.focus()
  }, [outcome])

  const run = async (action: () => Promise<void>) => {
    if (submitting.current) return
    submitting.current = true
    setBusy(true)
    setOutcome(undefined)
    try {
      await action()
    } catch (error) {
      // The session notice explains the other case.
      if (!isSessionRejection(error)) {
        setConfirming(false)
        setOutcome({ failed: true, message: explain(error) })
        await reload()
      }
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  const url = `/api/kb/documents/${document.id}`
  const reindex = () =>
    run(async () => {
      await write(`${url}/reindex`, {})
      setOutcome({ failed: false, message: 'Queued to be indexed again. Its history is below.' })
      await reload()
    })
  const confirmDelete = () =>
    run(async () => {
      await write(url, undefined, 'DELETE')
      await navigate('/knowledge/documents', { state: { deleted: document.title } })
    })

  return (
    <section aria-labelledby="actions-heading" className="card space-y-3">
      <h2 id="actions-heading" className="text-lg font-semibold">
        Actions
      </h2>
      {outcome && (
        <p
          ref={message}
          tabIndex={-1}
          role={outcome.failed ? 'alert' : 'status'}
          className={`rounded-lg border p-3 text-sm ${outcome.failed ? 'border-danger text-danger' : 'border-accent'}`}
        >
          {outcome.message}
        </p>
      )}
      {confirming ? (
        <div role="group" aria-labelledby="delete-question" className="space-y-3">
          <p id="delete-question" className="text-sm break-words">
            {`Delete “${document.title}”, its file and its passages? `}The AI will stop using it. This cannot be
            undone.{document.sourceTicket && ' Its ticket can then be published again.'} Past answers keep the passages that they cited.
          </p>
          <div className="flex flex-wrap gap-3">
            <button
              type="button"
              className="button border-danger text-danger"
              disabled={busy}
              onClick={() => void confirmDelete()}
            >
              Confirm: delete
            </button>
            <button
              ref={cancel}
              type="button"
              className="button"
              disabled={busy}
              onClick={() => setConfirming(false)}
            >
              Cancel
            </button>
          </div>
        </div>
      ) : (
        <div className="flex flex-wrap gap-3">
          <button
            type="button"
            className="button"
            disabled={busy || isBeingIndexed(document)}
            onClick={() => void reindex()}
          >
            Index again
          </button>
          <button
            ref={remove}
            type="button"
            className="button"
            disabled={busy}
            onClick={() => {
              setOutcome(undefined)
              setConfirming(true)
            }}
          >
            Delete…
          </button>
        </div>
      )}
    </section>
  )
}

function Passages({ document, chunks }: DocumentDetail) {
  return (
    <section aria-labelledby="passages-heading" className="card space-y-3">
      <h2 id="passages-heading" className="text-lg font-semibold">
        Passages
      </h2>
      {chunks.length === 0 ? (
        <p>
          {document.status === 'Pending'
            ? 'None yet: the document is not indexed.'
            : 'None: the AI cannot use this document.'}
        </p>
      ) : (
        <>
          <p className="text-muted text-sm">
            {`${passages(chunks.length)}. The AI searches these, not the whole file.`}
          </p>
          <ol className="space-y-2">
            {chunks.map((chunk) => (
              <li key={chunk.ordinal} className="border-line rounded-lg border p-3 text-sm">
                <details>
                  <summary className="cursor-pointer break-words">
                    {`${chunk.ordinal + 1}. ${chunk.heading ?? 'Without a heading'}`}
                    {chunk.page !== null && <span className="text-muted">{` · page ${chunk.page}`}</span>}
                  </summary>
                  <blockquote className="border-line mt-2 border-l-4 pl-3 break-words whitespace-pre-wrap">
                    {chunk.text}
                  </blockquote>
                </details>
              </li>
            ))}
          </ol>
        </>
      )}
    </section>
  )
}

function Jobs({ jobs }: { jobs: DocumentDetail['jobs'] }) {
  return (
    <section aria-labelledby="jobs-heading" className="card space-y-3">
      <h2 id="jobs-heading" className="text-lg font-semibold">
        Indexing history
      </h2>
      <ol className="space-y-2 text-sm">
        {jobs.map((job) => (
          <li key={job.id} className="break-words">
            {`${jobKindNames[job.kind]}: ${jobStatusNames[job.status]} · `}
            <DateTime value={job.finishedAt ?? job.createdAt} />
            {job.error && <span className="text-danger">{` · ${job.error}`}</span>}
          </li>
        ))}
      </ol>
    </section>
  )
}
