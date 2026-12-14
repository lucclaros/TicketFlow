import type { ReactNode } from 'react'
import { ThemeSelect } from '../../components/ThemeSelect'
import { SessionNotice } from './SessionNotice'

export function AuthLayout({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="flex min-h-screen flex-col">
      <header className="flex items-center justify-between p-4">
        <p className="font-semibold">TicketFlow</p>
        <ThemeSelect />
      </header>
      <main className="mx-auto w-full max-w-sm flex-1 px-4 pt-8 pb-16">
        <SessionNotice />
        <div className="card space-y-4">
          <h1 className="text-xl font-semibold">{title}</h1>
          {children}
        </div>
      </main>
    </div>
  )
}
