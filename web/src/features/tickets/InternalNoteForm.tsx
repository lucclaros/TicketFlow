import { useRef, useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useSession } from '../auth/sessionContext'
import { noteMaxLength, type InternalNote } from './ticket'

function explain(error: unknown) {
  if (error instanceof ApiError) {
    const fields = Object.values(error.fieldErrors)
    if (fields.length > 0) return fields.join(' ')
  }
  return 'The note could not be confirmed. Check the timeline before trying again.'
}

type Props = {
  ticketId: string
  /** Reloads the notes, so the timeline shows what was saved. */
  onSaved: () => void
}

/** For support staff. It looks different from a comment, because the requester reads those. */
export function InternalNoteForm({ ticketId, onSaved }: Props) {
  const { write } = useSession()
  const [draft, setDraft] = useState('')
  const [error, setError] = useState<string>()
  const [failure, setFailure] = useState('')
  const [saved, setSaved] = useState(false)
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting.current) return
    const body = draft.trim()
    const invalid = !body
      ? 'Write a note first.'
      : body.length > noteMaxLength
        ? `Use at most ${noteMaxLength} characters. There are ${body.length}.`
        : undefined
    setError(invalid)
    setFailure('')
    setSaved(false)
    if (invalid) return

    submitting.current = true
    setSending(true)
    try {
      await write<InternalNote>(`/api/tickets/${ticketId}/internal-notes`, { body })
      setDraft('')
      setSaved(true)
      onSaved()
    } catch (refused) {
      // The session notice explains the other case, and the draft stays.
      if (!isSessionRejection(refused)) {
        setFailure(explain(refused))
        onSaved()
      }
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  return (
    <form noValidate onSubmit={submit} className="card space-y-3 border-dashed">
      {failure && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
          {failure}
        </p>
      )}
      {saved && (
        <p role="status" className="border-accent rounded-lg border p-3 text-sm">
          Note saved.
        </p>
      )}
      <Field
        label="New internal note"
        name="note"
        hint={`Only support staff can read it. Up to ${noteMaxLength} characters.`}
        error={error}
      >
        {(control) => (
          <textarea
            {...control}
            rows={3}
            value={draft}
            readOnly={sending}
            onChange={(event) => {
              setDraft(event.target.value)
              setSaved(false)
            }}
          />
        )}
      </Field>
      <button type="submit" className="button" disabled={sending}>
        {sending ? 'Working…' : 'Save internal note'}
      </button>
    </form>
  )
}
