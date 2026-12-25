import { isBeingIndexed, type DocumentStatus, type KbDocument } from './document'

const icons: Record<DocumentStatus, string> = { Pending: '○', Ready: '✓', Failed: '!' }

/** Its status in words, with what the worker is doing about it. */
export function DocumentState({ document }: { document: KbDocument }) {
  const { status, latestJob } = document
  const working = latestJob?.status === 'Running' ? 'being indexed' : 'waiting to be indexed'
  return (
    <span className="border-line inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs">
      <span aria-hidden="true" className={status === 'Failed' ? 'text-danger' : 'text-accent'}>
        {icons[status]}
      </span>
      {isBeingIndexed(document) ? `${status}, ${working}` : status}
    </span>
  )
}
