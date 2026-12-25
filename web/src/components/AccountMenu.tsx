import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { roleNames, useSession, type User } from '../features/auth/sessionContext'
import { isSessionRejection } from '../lib/http'

export function AccountMenu({ user }: { user: User }) {
  const { signOut } = useSession()
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState(false)
  const [stillSignedIn, setStillSignedIn] = useState(false)
  const container = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!open) return
    const onPointerDown = (event: PointerEvent) => {
      if (!container.current?.contains(event.target as Node)) setOpen(false)
    }
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return
      setOpen(false)
      trigger.current?.focus()
    }
    document.addEventListener('pointerdown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [open])

  const leave = async () => {
    setBusy(true)
    setFailed(false)
    setStillSignedIn(false)
    try {
      // When the session ended this menu goes away with the account, so there is nothing to reset.
      if (!(await signOut())) {
        setBusy(false)
        setStillSignedIn(true)
      }
    } catch (error) {
      setBusy(false)
      // The session notice explains a rejected request; the menu closes so the account can be checked.
      if (isSessionRejection(error)) setOpen(false)
      else setFailed(true)
    }
  }

  return (
    <div
      ref={container}
      className="relative"
      onBlur={(event) => {
        // Close when keyboard focus moves outside the menu.
        if (event.relatedTarget && !event.currentTarget.contains(event.relatedTarget)) setOpen(false)
      }}
    >
      <button
        ref={trigger}
        type="button"
        className="button max-w-48 truncate"
        aria-expanded={open}
        aria-controls="account-menu"
        onClick={() => setOpen((current) => !current)}
      >
        <span className="sr-only">Account: </span>
        {user.displayName}
      </button>
      {open && (
        <div id="account-menu" className="card absolute right-0 z-10 mt-2 w-64 space-y-3 shadow-lg">
          <div className="text-sm break-words">
            <p className="font-medium">{user.displayName}</p>
            <p className="text-muted">{user.email}</p>
            <p className="text-muted">{roleNames[user.role]}</p>
          </div>
          {user.role !== 'Requester' && (
            <Link
              to="/access-tokens"
              className="text-accent block text-sm underline"
              onClick={() => setOpen(false)}
            >
              Access tokens
            </Link>
          )}
          <button type="button" className="button w-full" onClick={leave} disabled={busy}>
            {busy ? 'Signing out…' : 'Sign out'}
          </button>
          {stillSignedIn && (
            <p role="alert" className="text-danger text-sm">
              Your session was not ended. You are signed in as {user.displayName} ({user.email}). Try again.
            </p>
          )}
          {failed && (
            <p role="alert" className="text-danger text-sm">
              Could not sign out. Try again.
            </p>
          )}
        </div>
      )}
    </div>
  )
}
