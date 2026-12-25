import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useSession } from '../auth/sessionContext'
import type { Taken } from '../ai/analysis'
import { commentMaxLength, type CommentCreated, type Ticket } from './ticket'

const refusals: Record<string, string> = {
  version_conflict: 'Someone else changed this ticket while you were writing.',
  invalid_state: 'This ticket no longer takes comments.',
  action_not_allowed: 'You can no longer comment on this ticket.',
}

function explain(error: unknown) {
  if (error instanceof ApiError) {
    const reason = error.code && refusals[error.code]
    if (reason) return reason
    const fields = Object.values(error.fieldErrors)
    if (fields.length > 0) return fields.join(' ')
  }
  return 'The comment could not be confirmed.'
}

type Props = {
  ticket: Ticket
  /** A reply from an analysis, to edit here. It never replaces what is being written. */
  suggested?: Taken<string>
  onPosted: (ticket: Ticket) => void
  /** Reloads the ticket and its conversation. Resolves to false if that failed. */
  onReload: () => Promise<boolean>
}

export function CommentForm({ ticket, suggested, onPosted, onReload }: Props) {
  const { write } = useSession()
  // Kept here whatever happens to the ticket, until it is posted or the account changes.
  const [draft, setDraft] = useState('')
  const [error, setError] = useState<string>()
  const [failure, setFailure] = useState('')
  const [posted, setPosted] = useState(false)
  const [busy, setBusy] = useState(false)
  // While the POST is in flight the field is read-only: success clears exactly what was sent.
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)
  // Set when the screen may be out of date: nothing is sent until it has been reloaded.
  const [outdated, setOutdated] = useState(false)
  const alert = useRef<HTMLParagraphElement>(null)
  const canComment = ticket.actions.comment
  const field = useRef<HTMLTextAreaElement>(null)
  const [taken, setTaken] = useState<number>()

  // Not while sending: success clears exactly what was sent.
  if (suggested && suggested.id !== taken && !sending) {
    setTaken(suggested.id)
    setPosted(false)
    if (!draft.includes(suggested.value)) {
      setDraft(draft.trim() ? `${draft.trimEnd()}\n\n${suggested.value}` : suggested.value)
    }
  }

  useEffect(() => {
    if (taken) field.current?.focus()
  }, [taken])

  useEffect(() => {
    if (failure) alert.current?.focus()
  }, [failure])

  const reload = async () => {
    setBusy(true)
    const reloaded = await onReload()
    setOutdated(!reloaded)
    if (reloaded) setFailure((message) => `${message} It has been reloaded; check it before sending.`)
    setBusy(false)
  }

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting.current || busy) return
    const body = draft.trim()
    const invalid = !body
      ? 'Write a comment first.'
      : body.length > commentMaxLength
        ? `Use at most ${commentMaxLength} characters. There are ${body.length}.`
        : undefined
    setError(invalid)
    setFailure('')
    setPosted(false)
    if (invalid) return

    submitting.current = true
    setBusy(true)
    setSending(true)
    try {
      const created = await write<CommentCreated>(`/api/tickets/${ticket.id}/comments`, {
        body,
        version: ticket.version,
      })
      setDraft('')
      setPosted(true)
      onPosted(created.ticket)
    } catch (refused) {
      // The text can be edited again, also while the ticket is being reloaded.
      setSending(false)
      // The session notice explains this case, and the draft stays for the same account.
      if (!isSessionRejection(refused)) {
        setFailure(explain(refused))
        await reload()
      }
    } finally {
      submitting.current = false
      setSending(false)
      setBusy(false)
    }
  }

  // Without permission the form stays only while it holds text worth copying.
  if (!canComment && !draft) {
    return (
      <p className="text-muted text-sm">
        {ticket.status === 'Closed'
          ? 'This ticket is closed. The conversation is read-only.'
          : 'Only the requester, the assigned agent and administrators can comment.'}
      </p>
    )
  }

  return (
    <form noValidate onSubmit={submit} className="card space-y-3">
      {failure && (
        <p
          ref={alert}
          tabIndex={-1}
          role="alert"
          className="border-danger text-danger rounded-lg border p-3 text-sm"
        >
          {failure}
        </p>
      )}
      {posted && (
        <p role="status" className="border-accent rounded-lg border p-3 text-sm">
          Comment posted.
        </p>
      )}
      {outdated && (
        <div role="alert" className="border-danger rounded-lg border p-3 text-sm">
          <p>The ticket could not be reloaded. Reload it before sending again.</p>
          <button type="button" className="button mt-2" disabled={busy} onClick={() => void reload()}>
            Reload ticket
          </button>
        </div>
      )}
      {!canComment && (
        <p className="text-danger text-sm">
          You cannot comment on this ticket now. Your text is kept here so you can copy it.
        </p>
      )}
      <Field
        label="New comment"
        name="body"
        hint={`Up to ${commentMaxLength} characters.`}
        error={error}
      >
        {(control) => (
          <textarea
            {...control}
            ref={field}
            rows={4}
            value={draft}
            readOnly={sending}
            onChange={(event) => {
              setDraft(event.target.value)
              setPosted(false)
            }}
          />
        )}
      </Field>
      <button
        type="submit"
        className="button button-primary"
        disabled={busy || outdated || !canComment}
      >
        {busy ? 'Working…' : 'Post comment'}
      </button>
    </form>
  )
}
