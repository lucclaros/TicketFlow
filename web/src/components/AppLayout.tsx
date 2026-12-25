import { useEffect, useRef } from 'react'
import { Link, Outlet, useLocation } from 'react-router'
import type { User } from '../features/auth/sessionContext'
import { SessionNotice } from '../features/auth/SessionNotice'
import { AccountMenu } from './AccountMenu'
import { ThemeSelect } from './ThemeSelect'

function Navigation({ user, onNavigate }: { user: User; onNavigate?: () => void }) {
  const { pathname } = useLocation()
  // A ticket's page belongs to "Tickets"; the form has its own entry.
  const links = [
    { to: '/', label: 'Dashboard', current: pathname === '/' },
    {
      to: '/tickets',
      label: 'Tickets',
      current: pathname.startsWith('/tickets') && pathname !== '/tickets/new',
    },
    ...(user.role === 'Requester'
      ? [{ to: '/tickets/new', label: 'New ticket', current: pathname === '/tickets/new' }]
      : [
          { to: '/knowledge', label: 'Knowledge base', current: pathname.startsWith('/knowledge') },
          { to: '/ai-runs', label: 'AI runs', current: pathname === '/ai-runs' },
        ]),
  ]

  return (
    <nav aria-label="Main">
      <ul className="space-y-1">
        {links.map((link) => (
          <li key={link.to}>
            <Link
              to={link.to}
              onClick={onNavigate}
              aria-current={link.current ? 'page' : undefined}
              className="aria-[current=page]:bg-canvas aria-[current=page]:border-accent block rounded-lg border-l-4 border-transparent px-3 py-2 text-sm font-medium"
            >
              {link.label}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  )
}

export function AppLayout({ user }: { user: User }) {
  // A modal dialog provides focus trapping, Escape to close and focus restoration.
  const drawer = useRef<HTMLDialogElement>(null)
  const closeDrawer = () => drawer.current?.close()

  // A link inside the page disappears with it. Continue from the new content, not from the top.
  const { pathname } = useLocation()
  const content = useRef<HTMLElement>(null)
  const previous = useRef(pathname)
  useEffect(() => {
    if (previous.current === pathname) return
    previous.current = pathname
    if (document.activeElement === document.body) content.current?.focus()
  }, [pathname])

  return (
    <div className="min-h-screen md:flex">
      <a href="#content" className="skip-link">
        Skip to content
      </a>

      <aside className="bg-surface border-line hidden w-60 shrink-0 border-r p-4 md:block">
        <p className="mb-6 px-3 font-semibold">TicketFlow</p>
        <Navigation user={user} />
      </aside>

      <dialog
        ref={drawer}
        aria-label="Navigation"
        className="bg-surface text-ink border-line m-0 h-full max-h-full w-64 border-r p-4 backdrop:bg-black/50"
        onClick={(event) => {
          // A click on the dialog itself is a click on the backdrop.
          if (event.target === event.currentTarget) closeDrawer()
        }}
      >
        <div className="mb-6 flex items-center justify-between">
          <p className="px-3 font-semibold">TicketFlow</p>
          <button type="button" className="button" onClick={closeDrawer}>
            Close
          </button>
        </div>
        <Navigation user={user} onNavigate={closeDrawer} />
      </dialog>

      <div className="min-w-0 flex-1">
        <header className="bg-surface border-line flex flex-wrap items-center gap-3 border-b p-3">
          <button
            type="button"
            className="button md:hidden"
            aria-haspopup="dialog"
            onClick={() => drawer.current?.showModal()}
          >
            <span aria-hidden="true">☰ </span>Menu
          </button>
          <div className="ml-auto flex items-center gap-3">
            <ThemeSelect />
            <AccountMenu user={user} />
          </div>
        </header>
        <main ref={content} id="content" tabIndex={-1} className="mx-auto max-w-4xl p-4 md:p-8">
          <SessionNotice />
          <Outlet />
        </main>
      </div>
    </div>
  )
}
