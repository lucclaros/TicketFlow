import { useSession } from './sessionContext'

export function SessionNotice() {
  const { notice, dismissNotice } = useSession()
  if (!notice) return null

  return (
    <div className="border-danger bg-surface mb-4 flex items-start gap-3 rounded-lg border p-3 text-sm">
      <p role="alert" className="flex-1 break-words">
        <span aria-hidden="true">! </span>
        {notice}
      </p>
      <button type="button" className="button" onClick={dismissNotice}>
        Dismiss
      </button>
    </div>
  )
}
