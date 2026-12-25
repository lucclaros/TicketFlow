import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { LoadError, Loading } from '../../components/LoadState'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import { DateTime } from '../tickets/TicketBadges'

type Scope = 'tickets:read' | 'kb:read'

type AccessToken = {
  id: string
  name: string
  scopes: Scope[]
  createdAt: string
  expiresAt: string
  expired: boolean
}

type Created = { id: string; token: string; expiresAt: string }

const url = '/api/access-tokens'
const nameMaxLength = 100
/** The API accepts up to 90. */
const lifetimes = [7, 30, 90]

const scopeNames: Record<Scope, string> = {
  'tickets:read': 'Read tickets',
  'kb:read': 'Search the knowledge base',
}
const scopes = Object.keys(scopeNames) as Scope[]

/** The tokens that let a person's own programs, such as an MCP client, read TicketFlow as them. */
export function AccessTokensPage() {
  const tokens = useResource<AccessToken[]>(url)
  const [created, setCreated] = useState<Created & { name: string }>()

  return (
    <div className="space-y-4">
      <h1 className="text-2xl font-semibold">Access tokens</h1>
      <p>
        A token lets a program of yours, such as an MCP client, read TicketFlow as you. It can never change
        anything. Whoever has it can read what you can, so treat it as a password.
      </p>
      {created ? (
        <NewToken created={created} onDone={() => setCreated(undefined)} />
      ) : (
        <CreateForm onCreated={setCreated} onSent={() => void tokens.reload()} />
      )}
      <section aria-labelledby="tokens-heading" className="card space-y-3">
        <h2 id="tokens-heading" className="text-lg font-semibold">
          Your tokens
        </h2>
        {tokens.loading ? (
          <Loading label="Loading your tokens…" />
        ) : !tokens.data ? (
          <LoadError message="Your tokens could not be loaded." onRetry={tokens.retry} />
        ) : (
          <TokenList
            tokens={tokens.data}
            onRevoked={(id) => {
              // The value of a revoked token is of no use on the screen.
              if (!id || id === created?.id) setCreated(undefined)
              return tokens.reload()
            }}
          />
        )}
      </section>
    </div>
  )
}

type CreateProps = {
  onCreated: (created: Created & { name: string }) => void
  /** The server answered, or may have done it: the list can be different. */
  onSent: () => void
}

function CreateForm({ onCreated, onSent }: CreateProps) {
  const { write } = useSession()
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [failure, setFailure] = useState('')
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting.current) return
    const data = new FormData(event.currentTarget)
    const name = (data.get('name') as string).trim()
    const chosen = data.getAll('scopes')

    const invalid: Record<string, string> = {}
    if (!name) invalid.name = 'Give the token a name.'
    else if (name.length > nameMaxLength) invalid.name = `Use at most ${nameMaxLength} characters.`
    if (chosen.length === 0) invalid.scopes = 'Choose at least one permission.'
    setErrors(invalid)
    setFailure('')
    if (Object.keys(invalid).length > 0) return

    submitting.current = true
    setSending(true)
    try {
      const expiresInDays = Number(data.get('expiresInDays'))
      const created = await write<Created>(url, { name, scopes: chosen, expiresInDays })
      onCreated({ ...created, name })
      onSent()
    } catch (error) {
      // The session notice explains this case.
      if (isSessionRejection(error)) return
      if (error instanceof ApiError && error.code === 'access_token_limit') {
        setFailure(error.message)
      } else if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        setErrors(error.fieldErrors)
      } else {
        setFailure('It could not be confirmed. If the token is in your list, revoke it and create another.')
        onSent()
      }
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  return (
    <form noValidate onSubmit={submit} aria-labelledby="create-heading" className="card space-y-4">
      <h2 id="create-heading" className="text-lg font-semibold">
        Create a token
      </h2>
      <Field label="Name" name="name" hint="Where you will use it, such as “Claude Desktop”." error={errors.name}>
        {(control) => <input {...control} type="text" autoComplete="off" />}
      </Field>
      <fieldset className="space-y-1" aria-describedby={errors.scopes ? 'scopes-error' : undefined}>
        <legend className="text-sm font-medium">What it can do</legend>
        {scopes.map((scope) => (
          <label key={scope} className="flex items-center gap-2">
            <input type="checkbox" name="scopes" value={scope} defaultChecked />
            {scopeNames[scope]}
          </label>
        ))}
        {errors.scopes && (
          <p id="scopes-error" className="text-danger text-sm">
            <span aria-hidden="true">! </span>
            {errors.scopes}
          </p>
        )}
      </fieldset>
      <Field label="Expires in" name="expiresInDays" error={errors.expiresInDays}>
        {(control) => (
          <select {...control} defaultValue={30}>
            {lifetimes.map((days) => (
              <option key={days} value={days}>
                {days} days
              </option>
            ))}
          </select>
        )}
      </Field>
      <button type="submit" className="button button-primary" disabled={sending}>
        {sending ? 'Creating…' : 'Create token'}
      </button>
      {failure && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
          {failure}
        </p>
      )}
    </form>
  )
}

/** The only time that the value is on the screen. It is kept nowhere else. */
function NewToken({ created, onDone }: { created: Created & { name: string }; onDone: () => void }) {
  const [copied, setCopied] = useState('')
  const heading = useRef<HTMLHeadingElement>(null)
  const value = useRef<HTMLInputElement>(null)
  useEffect(() => heading.current?.focus(), [])

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(created.token)
      setCopied('Copied.')
    } catch {
      // Without permission, or without HTTPS.
      value.current?.select()
      setCopied('It could not be copied. The token is selected: copy it yourself.')
    }
  }

  return (
    <section aria-labelledby="new-token-heading" className="card border-accent space-y-3">
      <h2 ref={heading} tabIndex={-1} id="new-token-heading" className="text-lg font-semibold break-words">
        {`Token created: ${created.name}`}
      </h2>
      <p>Copy it now. For your safety, TicketFlow does not keep it and cannot show it again.</p>
      <Field label="Your new token" name="new-token">
        {(control) => (
          <input
            {...control}
            ref={value}
            type="text"
            readOnly
            autoComplete="off"
            spellCheck={false}
            className="input font-mono"
            value={created.token}
          />
        )}
      </Field>
      <div className="flex flex-wrap gap-3">
        <button type="button" className="button button-primary" onClick={copy}>
          Copy
        </button>
        <button type="button" className="button" onClick={onDone}>
          Done, hide it
        </button>
      </div>
      <div role="status" className="text-sm">
        {copied}
      </div>
    </section>
  )
}

type ListProps = {
  tokens: AccessToken[]
  /** Without an ID, all of them. */
  onRevoked: (id?: string) => Promise<boolean>
}

function TokenList({ tokens, onRevoked }: ListProps) {
  const { write } = useSession()
  // What is being confirmed: a token's ID, or all of them.
  const [asking, setAsking] = useState<string>()
  // Whose button takes the focus back when it returns.
  const [cancelled, setCancelled] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [outcome, setOutcome] = useState('')
  const [failed, setFailed] = useState(false)
  const status = useRef<HTMLDivElement>(null)

  const revoke = async (token?: AccessToken) => {
    if (busy) return
    setBusy(true)
    setFailed(false)
    try {
      await write(token ? `${url}/${token.id}` : url, undefined, 'DELETE').catch((error: unknown) => {
        // Already revoked, in another tab for example.
        if (!(error instanceof ApiError && error.code === 'access_token_not_found')) throw error
      })
      setOutcome(token ? `Revoked: ${token.name}.` : 'All your tokens are revoked.')
      setAsking(undefined)
      await onRevoked(token?.id)
      // The button that was used is gone.
      status.current?.focus()
    } catch (error) {
      if (!isSessionRejection(error)) setFailed(true)
    } finally {
      setBusy(false)
    }
  }

  const ask = (id: string) => {
    setAsking(id)
    setFailed(false)
    setOutcome('')
  }

  const confirmation = (label: string, token?: AccessToken) => (
    <div role="group" aria-labelledby="revoke-question" className="space-y-3">
      <p id="revoke-question" className="text-sm break-words">
        {token ? `Revoke “${token.name}”? ` : 'Revoke all your tokens? '}
        {`The programs that use ${token ? 'it' : 'them'} stop working at once.`}
      </p>
      <div className="flex flex-wrap gap-3">
        <button
          type="button"
          className="button border-danger text-danger"
          disabled={busy}
          onClick={() => void revoke(token)}
        >
          {label}
        </button>
        <button
          type="button"
          autoFocus
          className="button"
          disabled={busy}
          onClick={() => {
            setCancelled(asking)
            setAsking(undefined)
          }}
        >
          Cancel
        </button>
      </div>
    </div>
  )

  return (
    <>
      <div ref={status} tabIndex={-1} role="status" className="text-sm break-words">
        {outcome}
      </div>
      {failed && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
          It could not be confirmed, so it may still work. Try again.
        </p>
      )}
      {tokens.length === 0 ? (
        <p>You have no tokens.</p>
      ) : (
        <>
          <ul className="divide-line divide-y">
            {tokens.map((token) => (
              <li key={token.id} className="space-y-2 py-3">
                <p className="font-medium break-words">{token.name}</p>
                <p className="text-muted text-sm">
                  {`${token.scopes.map((scope) => scopeNames[scope]).join(', ')} · Created `}
                  <DateTime value={token.createdAt} />
                  {token.expired ? ' · Expired ' : ' · Expires '}
                  <DateTime value={token.expiresAt} />
                </p>
                {asking === token.id ? (
                  confirmation('Confirm: revoke', token)
                ) : (
                  <button
                    type="button"
                    autoFocus={cancelled === token.id}
                    className="button"
                    aria-label={`Revoke ${token.name}…`}
                    disabled={busy}
                    onClick={() => ask(token.id)}
                  >
                    Revoke…
                  </button>
                )}
              </li>
            ))}
          </ul>
          {tokens.length > 1 &&
            (asking === 'all' ? (
              confirmation('Confirm: revoke all')
            ) : (
              <button
                type="button"
                autoFocus={cancelled === 'all'}
                className="button"
                disabled={busy}
                onClick={() => ask('all')}
              >
                Revoke all…
              </button>
            ))}
        </>
      )}
    </>
  )
}
