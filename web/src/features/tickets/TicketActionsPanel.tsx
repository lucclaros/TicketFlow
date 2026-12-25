import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { ApiError, isSessionRejection, type WriteMethod } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import type { Classification, Taken } from '../ai/analysis'
import { priorities, type Agent, type Category, type Ticket } from './ticket'
import { TransitionActions } from './TransitionActions'

const refusals: Record<string, string> = {
  version_conflict: 'Someone else changed this ticket while you were working.',
  invalid_state: 'That is no longer possible in the current status of the ticket.',
  assignee_required: 'The ticket needs an assignee first.',
  action_not_allowed: 'You are not allowed to do that on this ticket any more.',
}

function explain(error: unknown, reloaded: boolean) {
  if (error instanceof ApiError) {
    const reason = error.code && refusals[error.code]
    if (reason) {
      return reloaded
        ? `${reason} The ticket has been reloaded; check it before trying again.`
        : `${reason} It could not be reloaded: reload it before trying again.`
    }
    const fields = Object.values(error.fieldErrors)
    if (fields.length > 0) return fields.join(' ')
  }
  return 'The change could not be confirmed. Check the ticket before trying again.'
}

type Props = {
  ticket: Ticket
  /** From an analysis: it fills the classification form in, and the person saves it. */
  suggested?: Taken<Classification>
  onChanged: (ticket: Ticket) => void
  /** Reloads the ticket after the server refused a change. Resolves to false if that failed. */
  onRefused: () => Promise<boolean>
}

export function TicketActionsPanel({ ticket, suggested, onChanged, onRefused }: Props) {
  const session = useSession()
  const [busy, setBusy] = useState(false)
  const [drafting, setDrafting] = useState(false)
  const [outcome, setOutcome] = useState<{ failed: boolean; message: string }>()
  const message = useRef<HTMLParagraphElement>(null)
  // A suggestion is used up once the ticket is classified.
  const [used, setUsed] = useState<number>()
  const suggestion = suggested && suggested.id !== used ? suggested : undefined

  // The button that was used may be gone afterwards, so keyboard users continue from the outcome.
  useEffect(() => {
    if (outcome) message.current?.focus()
  }, [outcome])

  /** Sends one change. It is never repeated: after a refusal the user decides again. */
  const change = async (path: string, payload: object, method: WriteMethod = 'PUT') => {
    setBusy(true)
    setOutcome(undefined)
    try {
      const updated = await session.write<Ticket>(
        `/api/tickets/${ticket.id}/${path}`,
        { ...payload, version: ticket.version },
        method,
      )
      onChanged(updated)
      setOutcome({ failed: false, message: 'Ticket updated.' })
      return true
    } catch (error) {
      // The session notice explains this case.
      if (!isSessionRejection(error)) {
        const reloaded = await onRefused()
        setOutcome({ failed: true, message: explain(error, reloaded) })
      }
      return false
    } finally {
      setBusy(false)
    }
  }

  if (session.status !== 'authenticated') return null

  const { take, assign, unassign, classify, transitions } = ticket.actions
  const assignment = take || assign || unassign
  // Hidden rather than removed when there is nothing to offer: text being written must survive a
  // reload that takes its action away.
  const empty = !assignment && !classify && !outcome && transitions.length === 0 && !drafting

  return (
    <section aria-labelledby="actions-heading" className="card space-y-4" hidden={empty}>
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
      <TransitionActions
        ticket={ticket}
        busy={busy}
        onDraftingChange={setDrafting}
        onSend={(status, comment) => change('status', { status, comment }, 'POST')}
      />
      {assignment && (
        <div className="flex flex-wrap items-end gap-3">
          {take && (
            <button
              type="button"
              className="button button-primary"
              disabled={busy}
              onClick={() => change('assignee', { assigneeId: session.user.id })}
            >
              Take ticket
            </button>
          )}
          {assign && (
            <AssignForm
              key={ticket.version}
              current={ticket.assigneeId}
              busy={busy}
              onAssign={(assigneeId) => change('assignee', { assigneeId })}
            />
          )}
          {unassign && (
            <button
              type="button"
              className="button"
              disabled={busy}
              onClick={() => change('assignee', { assigneeId: null })}
            >
              Unassign
            </button>
          )}
        </div>
      )}
      {classify && (
        <ClassifyForm
          key={`${ticket.version}-${suggestion?.id}`}
          ticket={ticket}
          suggestion={suggestion}
          busy={busy}
          onSave={async (values) => {
            if (await change('classification', values)) setUsed(suggestion?.id)
          }}
        />
      )}
    </section>
  )
}

type AssignProps = { current: string | null; busy: boolean; onAssign: (id: string) => void }

function AssignForm({ current, busy, onAssign }: AssignProps) {
  const { data, error, retry } = useResource<Agent[]>('/api/agents')
  const [selected, setSelected] = useState('')

  if (error !== undefined && !data) {
    return (
      <p role="alert" className="text-sm">
        The list of agents could not be loaded.{' '}
        <button type="button" className="button" onClick={retry}>
          Try again
        </button>
      </p>
    )
  }

  return (
    <form
      className="flex flex-wrap items-end gap-3"
      onSubmit={(event) => {
        event.preventDefault()
        if (selected) onAssign(selected)
      }}
    >
      <Field label="Assign to" name="assigneeId">
        {(control) => (
          <select {...control} value={selected} onChange={(event) => setSelected(event.target.value)}>
            <option value="">Choose a person</option>
            {data
              ?.filter((agent) => agent.id !== current)
              .map((agent) => (
                <option key={agent.id} value={agent.id}>
                  {agent.displayName}
                </option>
              ))}
          </select>
        )}
      </Field>
      <button type="submit" className="button" disabled={busy || !selected}>
        Assign
      </button>
    </form>
  )
}

type ClassifyProps = {
  ticket: Ticket
  suggestion?: Taken<Classification>
  busy: boolean
  onSave: (values: { categoryId: number; priority: string }) => void
}

function ClassifyForm({ ticket, suggestion, busy, onSave }: ClassifyProps) {
  const form = useRef<HTMLFormElement>(null)
  const { data, error } = useResource<Category[]>('/api/categories')

  // The current category stays selectable even if it has been retired.
  const categories =
    data && !data.some((category) => category.id === ticket.category.id)
      ? [ticket.category, ...data]
      : (data ?? [ticket.category])

  const suggestedCategory = categories.find((c) => c.name === suggestion?.value.category)

  // The button that filled the form in is further down, so the person continues from here. The
  // select is drawn again when the categories arrive, so not before that.
  const settled = data !== undefined || error !== undefined
  useEffect(() => {
    if (suggestion && settled) form.current?.querySelector('select')?.focus()
  }, [suggestion, settled])

  const save = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    onSave({
      categoryId: Number(values.get('categoryId')),
      priority: String(values.get('priority')),
    })
  }

  return (
    <form ref={form} className="flex flex-wrap items-end gap-3" onSubmit={save}>
      {suggestion && (
        <p role="status" className="w-full text-sm">
          Filled in from the analysis. Check it, then save it.
          {data && !suggestedCategory && ` There is no category "${suggestion.value.category}" now.`}
        </p>
      )}
      <Field label="Category" name="categoryId">
        {(control) => (
          // Keyed so that the selection is applied again once the categories arrive.
          <select
            key={categories.length}
            {...control}
            defaultValue={suggestedCategory?.id ?? ticket.category.id}
          >
            {categories.map((category) => (
              <option key={category.id} value={category.id}>
                {category.name}
              </option>
            ))}
          </select>
        )}
      </Field>
      <Field label="Priority" name="priority">
        {(control) => (
          <select {...control} defaultValue={suggestion?.value.priority ?? ticket.priority}>
            {priorities.map((priority) => (
              <option key={priority} value={priority}>
                {priority}
              </option>
            ))}
          </select>
        )}
      </Field>
      <button type="submit" className="button" disabled={busy}>
        Save classification
      </button>
    </form>
  )
}
