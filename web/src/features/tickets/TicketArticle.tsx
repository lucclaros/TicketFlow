import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { Field } from '../../components/Field'
import { LoadError, Loading } from '../../components/LoadState'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import { titleMaxLength, type DocumentStatus } from '../knowledge/document'
import type { Ticket } from './ticket'

type Kind = 'Name' | 'Email' | 'Phone' | 'Card' | 'IpAddress' | 'Password' | 'Token'

type Article = {
  canPublish: boolean
  document: { id: string; title: string; status: DocumentStatus } | null
}

type Draft = { title: string; body: string; replaced: { kind: Kind; count: number }[] }

const bodyMaxLength = 20_000

const kinds: Record<Kind, [one: string, many: string]> = {
  Name: ['name', 'names'],
  Email: ['email address', 'email addresses'],
  Phone: ['phone number', 'phone numbers'],
  Card: ['card number', 'card numbers'],
  IpAddress: ['IP address', 'IP addresses'],
  Password: ['password', 'passwords'],
  Token: ['token or key', 'tokens or keys'],
}

const states: Record<DocumentStatus, string> = {
  Pending: 'The AI cannot use it yet: it is not indexed.',
  Ready: 'The AI can use it when it answers support staff.',
  Failed: 'It could not be indexed, so the AI cannot use it.',
}

/** What the server says is still in the text, as a list of its own words. */
function found(error: unknown) {
  if (!(error instanceof ApiError) || error.code !== 'kb_article_not_redacted') return undefined
  const { findings } = error.body as { findings?: { kind: Kind; text: string }[] }
  return findings?.map(({ kind, text }) => `${kinds[kind][0]}: ${text}`)
}

function explain(error: unknown) {
  if (error instanceof ApiError) {
    if (error.code === 'kb_article_not_redacted') {
      return 'Nothing was published. The text still seems to have personal data or a secret. Remove or reword:'
    }
    if (error.code === 'kb_ticket_published') return 'Someone already published this ticket.'
    if (error.code === 'kb_document_duplicate') {
      const { documentTitle } = error.body as { documentTitle?: string }
      return `Another document already has the same text${documentTitle ? `: ${documentTitle}` : ''}.`
    }
    if (error.code === 'invalid_state') return 'The ticket is no longer resolved, so it cannot be published.'
    if (error.code === 'action_not_allowed') return 'You can no longer publish this ticket.'
    const fields = Object.values(error.fieldErrors)
    if (fields.length > 0) return fields.join(' ')
  }
  return 'It could not be confirmed. Try again: a ticket is never published twice.'
}

/** Turns a resolved ticket into an article for support staff. A person reads the text before it is stored. */
export function TicketArticle({ ticket }: { ticket: Ticket }) {
  const article = useResource<Article>(`/api/tickets/${ticket.id}/article`)
  const [writing, setWriting] = useState(false)
  const [published, setPublished] = useState(false)

  // Who may publish depends on both. A draft in progress stays: the server decides when it is sent.
  const state = `${ticket.status} ${ticket.assigneeId}`
  const shown = useRef(state)
  const { reload } = article
  useEffect(() => {
    if (shown.current === state) return
    shown.current = state
    void reload()
  }, [state, reload])

  const { data } = article
  // Not shown while it loads: most tickets have no such section, and it would come and go.
  if (article.loading) return null
  if (!writing && data && !data.canPublish && !data.document) return null

  return (
    <section aria-labelledby="article-heading" className="card space-y-3">
      <h2 id="article-heading" className="text-lg font-semibold">
        Knowledge base article
      </h2>
      {!data ? (
        <LoadError message="The article could not be checked." onRetry={article.retry} />
      ) : data.document ? (
        <>
          {published && <Published />}
          <p className="text-sm break-words">
            {'Published for support staff: '}
            <Link className="text-accent underline" to={`/knowledge/documents/${data.document.id}`}>
              {data.document.title}
            </Link>
          </p>
          <p className="text-muted text-sm">{states[data.document.status]}</p>
        </>
      ) : writing ? (
        <ArticleForm
          ticketId={ticket.id}
          onCancel={() => setWriting(false)}
          onPublished={(value) => {
            setWriting(false)
            setPublished(true)
            article.set(value)
          }}
          onRefused={() => void article.reload()}
        />
      ) : (
        <>
          <p className="text-sm">
            Share how this ticket was solved. You read and edit the text first, and only support staff can find it.
          </p>
          <button type="button" className="button" onClick={() => setWriting(true)}>
            Prepare an article
          </button>
        </>
      )}
    </section>
  )
}

/** The form that was used is gone: go on from here. */
function Published() {
  const message = useRef<HTMLParagraphElement>(null)
  useEffect(() => message.current?.focus(), [])
  return (
    <p ref={message} tabIndex={-1} role="status" className="border-accent rounded-lg border p-3 text-sm">
      Article published.
    </p>
  )
}

type FormProps = {
  ticketId: string
  onCancel: () => void
  onPublished: (article: Article) => void
  /** Someone else may have published it, or changed the ticket. */
  onRefused: () => void
}

function ArticleForm({ ticketId, ...on }: FormProps) {
  const draft = useResource<Draft>(`/api/tickets/${ticketId}/article/draft`)
  if (draft.loading) return <Loading label="Preparing the article…" />
  if (!draft.data) {
    return (
      <>
        <LoadError message="The article could not be prepared." onRetry={draft.retry} />
        <button type="button" className="button" onClick={on.onCancel}>
          Cancel
        </button>
      </>
    )
  }
  return <DraftForm ticketId={ticketId} draft={draft.data} {...on} />
}

function DraftForm({ ticketId, draft, onCancel, onPublished, onRefused }: FormProps & { draft: Draft }) {
  const { write } = useSession()
  const [title, setTitle] = useState(draft.title)
  const [body, setBody] = useState(draft.body)
  const [errors, setErrors] = useState<{ title?: string; body?: string }>({})
  const [failure, setFailure] = useState<{ message: string; found?: string[] }>()
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)

  const warning = useRef<HTMLDivElement>(null)
  useEffect(() => warning.current?.focus(), [])
  const alert = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (failure) alert.current?.focus()
  }, [failure])

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting.current) return
    const check = (value: string, max: number) =>
      !value.trim()
        ? 'Write something first.'
        : value.trim().length > max
          ? `Use at most ${max} characters. There are ${value.trim().length}.`
          : undefined
    const invalid = { title: check(title, titleMaxLength), body: check(body, bodyMaxLength) }
    setErrors(invalid)
    setFailure(undefined)
    if (invalid.title || invalid.body) return

    submitting.current = true
    setSending(true)
    try {
      onPublished(await write<Article>(`/api/tickets/${ticketId}/article`, { title, body }))
    } catch (error) {
      // The session notice explains the other case, and the text stays.
      if (!isSessionRejection(error)) {
        setFailure({ message: explain(error), found: found(error) })
        if (!found(error)) onRefused()
      }
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  const replaced = draft.replaced.map(({ kind, count }) => `${count} ${kinds[kind][count === 1 ? 0 : 1]}`)

  return (
    <form noValidate onSubmit={submit} className="space-y-3">
      <div ref={warning} tabIndex={-1} className="border-line space-y-2 rounded-lg border p-3 text-sm">
        <p className="font-medium">Read all of it before you publish: the automatic check can miss things.</p>
        <p>
          {replaced.length > 0
            ? `It replaced ${replaced.join(', ')}.`
            : 'It found nothing to replace.'}
          {' Look for people who are not on this ticket, names in lowercase, passwords inside a sentence or a table, '}
          codes, computer and user names, addresses and identity numbers.
        </p>
        <p>The text comes from the description and the resolution. Internal notes are not in it.</p>
      </div>
      {failure && (
        <div
          ref={alert}
          tabIndex={-1}
          role="alert"
          className="border-danger text-danger rounded-lg border p-3 text-sm break-words"
        >
          <p>{failure.message}</p>
          {failure.found && (
            <ul className="mt-1 list-disc pl-5">
              {failure.found.map((item) => (
                <li key={item}>{item}</li>
              ))}
            </ul>
          )}
        </div>
      )}
      <Field label="Article title" name="article-title" error={errors.title}>
        {(control) => (
          <input
            {...control}
            type="text"
            value={title}
            readOnly={sending}
            onChange={(event) => setTitle(event.target.value)}
          />
        )}
      </Field>
      <Field
        label="Article text"
        name="article-body"
        hint="Markdown. Only support staff will be able to read it."
        error={errors.body}
      >
        {(control) => (
          <textarea
            {...control}
            rows={14}
            value={body}
            readOnly={sending}
            onChange={(event) => setBody(event.target.value)}
          />
        )}
      </Field>
      <div className="flex flex-wrap gap-3">
        <button type="submit" className="button button-primary" disabled={sending}>
          {sending ? 'Working…' : 'Publish for support staff'}
        </button>
        <button type="button" className="button" disabled={sending} onClick={onCancel}>
          Discard
        </button>
      </div>
    </form>
  )
}
