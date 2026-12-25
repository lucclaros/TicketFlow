import { Link, useLocation } from 'react-router'

const pages = [
  { to: '/knowledge', label: 'Ask' },
  { to: '/knowledge/documents', label: 'Documents' },
]

export function KnowledgeNav() {
  const { pathname } = useLocation()
  return (
    <nav aria-label="Knowledge base" className="flex flex-wrap gap-2">
      {pages.map(({ to, label }) => (
        <Link
          key={to}
          to={to}
          aria-current={pathname === to ? 'page' : undefined}
          className="button aria-[current=page]:border-accent aria-[current=page]:border-2"
        >
          {label}
        </Link>
      ))}
    </nav>
  )
}
