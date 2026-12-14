import { useState } from 'react'

const storageKey = 'ticketflow-theme'

export function ThemeSelect() {
  const [theme, setTheme] = useState(() => document.documentElement.dataset.theme ?? 'system')

  const choose = (next: string) => {
    setTheme(next)
    if (next === 'system') delete document.documentElement.dataset.theme
    else document.documentElement.dataset.theme = next

    try {
      localStorage.setItem(storageKey, next)
    } catch {
      // The choice still applies until the page is reloaded.
    }
  }

  return (
    <label className="text-muted flex items-center gap-2 text-sm">
      <span className="sr-only sm:not-sr-only">Theme</span>
      <select className="button text-ink" value={theme} onChange={(e) => choose(e.target.value)}>
        <option value="system">System</option>
        <option value="light">Light</option>
        <option value="dark">Dark</option>
      </select>
    </label>
  )
}
