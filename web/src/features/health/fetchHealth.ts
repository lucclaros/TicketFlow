export type SystemHealth = 'healthy' | 'database-unreachable' | 'api-unreachable'

export async function fetchHealth(signal: AbortSignal): Promise<SystemHealth> {
  try {
    const response = await fetch('/api/health', { signal })
    // A proxy can also answer with an error status, so the body decides what the API said.
    const body = (await response.json()) as { database?: string }

    if (response.ok && body.database === 'Reachable') return 'healthy'
    if (body.database === 'Unreachable') return 'database-unreachable'
    return 'api-unreachable'
  } catch (error) {
    if (signal.aborted) throw error
    return 'api-unreachable'
  }
}
