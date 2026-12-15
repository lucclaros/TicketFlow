import { useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { commentMaxLength, type Status, type Ticket, type Transition } from './ticket'

function actionName(from: Status, to: Status) {
  if (to === 'Closed') return 'Close ticket'
  if (to === 'Resolved') return 'Resolve'
  if (to === 'WaitingForRequester') return 'Wait for requester'
  if (from === 'Open') return 'Start progress'
  return from === 'Resolved' ? 'Reopen' : 'Resume progress'
}

function commentName(to: Status) {
  if (to === 'Resolved') return 'Resolution comment'
  return to === 'Closed' ? 'Reason for closing' : 'Reason for reopening'
}

type Draft = {
  to: Status
  title: string
  requiresComment: boolean
  text: string
  error?: string
  /** The button that opened the form, to return the focus there on cancel. */
  opener: HTMLElement
}

type Props = {
  ticket: Ticket
  busy: boolean
  onDraftingChange: (drafting: boolean) => void
  /** Resolves to true when the change was saved. */
  onSend: (status: Status, comment?: string) => Promise<boolean>
}

export function TransitionActions({ ticket, busy, onDraftingChange, onSend }: Props) {
  // Kept here, not inside the buttons, so it outlives a reload of the ticket after a conflict.
  const [draft, setDraft] = useState<Draft>()
  const { transitions } = ticket.actions
  const available = draft && transitions.some((transition) => transition.status === draft.to)

  const update = (next: Draft | undefined) => {
    setDraft(next)
    onDraftingChange(next !== undefined)
  }

  const choose = ({ status, requiresComment }: Transition, opener: HTMLElement) => {
    // Closing cannot be undone and the others need text: both ask before sending.
    if (requiresComment || status === 'Closed') {
      const title = actionName(ticket.status, status)
      const text = draft?.to === status ? draft.text : ''
      update({ to: status, title, requiresComment, text, opener })
    } else {
      void onSend(status)
    }
  }

  const confirm = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!draft) return
    const comment = draft.text.trim()

    if (draft.requiresComment) {
      const error = !comment
        ? 'Write a comment first.'
        : comment.length > commentMaxLength
          ? `Use at most ${commentMaxLength} characters. There are ${comment.length}.`
          : undefined
      if (error) return update({ ...draft, error })
    }

    update({ ...draft, error: undefined })
    if (await onSend(draft.to, draft.requiresComment ? comment : undefined)) update(undefined)
  }

  return (
    <>
      {transitions.length > 0 && (
        <div className="flex flex-wrap gap-3">
          {transitions.map((transition) => (
            <button
              key={transition.status}
              type="button"
              className="button"
              disabled={busy}
              onClick={(event) => choose(transition, event.currentTarget)}
            >
              {actionName(ticket.status, transition.status)}
            </button>
          ))}
        </div>
      )}
      {draft && (
        <form noValidate className="border-line space-y-3 rounded-lg border p-3" onSubmit={confirm}>
          {draft.to === 'Closed' && <p className="text-sm">Closing is final.</p>}
          {!available && (
            <p className="text-danger text-sm">
              This action is no longer available. Your text is kept here so you can copy it.
            </p>
          )}
          {draft.requiresComment && (
            <Field
              label={commentName(draft.to)}
              name="comment"
              hint={`Up to ${commentMaxLength} characters.`}
              error={draft.error}
            >
              {(control) => (
                <textarea
                  {...control}
                  rows={4}
                  autoFocus
                  value={draft.text}
                  onChange={(event) => update({ ...draft, text: event.target.value })}
                />
              )}
            </Field>
          )}
          <div className="flex flex-wrap gap-3">
            <button type="submit" className="button button-primary" disabled={busy || !available}>
              {`Confirm: ${draft.title.toLowerCase()}`}
            </button>
            <button
              type="button"
              className="button"
              onClick={() => {
                draft.opener.focus()
                update(undefined)
              }}
            >
              Cancel
            </button>
          </div>
        </form>
      )}
    </>
  )
}
