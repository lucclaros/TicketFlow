import type { ReactNode } from 'react'

/** A titled part of what a run produced. */
export function Part({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="space-y-2">
      <h3 className="font-semibold">{title}</h3>
      {children}
    </div>
  )
}
