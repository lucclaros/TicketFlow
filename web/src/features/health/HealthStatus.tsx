import { useEffect, useState } from 'react'
import { fetchHealth, type SystemHealth } from './fetchHealth'

const messages: Record<SystemHealth | 'loading', { icon: string; text: string }> = {
  loading: { icon: '…', text: 'Checking system status' },
  healthy: { icon: '✓', text: 'API and database are available' },
  'database-unreachable': { icon: '!', text: 'API is running, but the database is unreachable' },
  'api-unreachable': { icon: '✕', text: 'API is unreachable' },
}

export function HealthStatus() {
  const [health, setHealth] = useState<SystemHealth | 'loading'>('loading')
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    fetchHealth(controller.signal).then(setHealth, () => {
      // Aborted because the component unmounted or a new check started.
    })
    return () => controller.abort()
  }, [attempt])

  const checkAgain = () => {
    setHealth('loading')
    setAttempt((current) => current + 1)
  }

  const { icon, text } = messages[health]

  return (
    <section aria-labelledby="status-title" className="card space-y-3">
      <h2 id="status-title" className="font-semibold">System status</h2>
      <p role="status" data-health={health}>
        <span aria-hidden="true">{icon}</span> {text}
      </p>
      <button type="button" className="button" onClick={checkAgain} disabled={health === 'loading'}>
        Check again
      </button>
    </section>
  )
}
