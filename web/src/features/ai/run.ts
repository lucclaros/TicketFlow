import { useEffect, useState } from 'react'
import { ApiError } from '../../lib/http'
import { useSession } from '../auth/sessionContext'

export type RunStatus = 'Queued' | 'Running' | 'Succeeded' | 'Failed'

/** What every AI run has, whatever its kind. */
export type Run = { id: string; status: RunStatus; error: string | null }

export type RunSource = {
  chunkId: string
  documentId: string
  title: string
  heading: string | null
  page: number | null
  text: string
}

export const isOver = (run: { status: RunStatus }) =>
  run.status === 'Succeeded' || run.status === 'Failed'

const pollMs = 1000

/** Follows a run until it is over. The run goes on in the server whatever happens to this page. */
export function useRun<T extends Run>(id: string | undefined) {
  const { read } = useSession()
  const [state, setState] = useState<{ id: string; run?: T; unread: boolean }>()

  const current = state && state.id === id ? state : undefined
  const run = current?.run
  const over = !!run && isOver(run)
  // The run could not be read. Reading it again is enough.
  const unread = !!current?.unread

  useEffect(() => {
    if (!id || over || unread) return
    let stopped = false
    let timer: ReturnType<typeof setTimeout>

    const check = async () => {
      try {
        const next = await read<T>(`/api/ai/runs/${id}`)
        if (stopped) return
        setState({ id, run: next, unread: false })
        if (!isOver(next)) timer = setTimeout(check, pollMs)
      } catch {
        if (!stopped) setState((previous) => ({
          id,
          run: previous?.id === id ? previous.run : undefined,
          unread: true,
        }))
      }
    }
    void check()

    return () => {
      stopped = true
      clearTimeout(timer)
    }
  }, [id, over, unread, read])

  return {
    run,
    over,
    unread,
    waiting: !!id && !over && !unread,
    retry: () => setState((previous) => previous && { ...previous, unread: false }),
  }
}

/** Why a run could not be started, for people. */
export function explainStart(error: unknown, otherwise: string) {
  if (error instanceof ApiError) {
    if (error.status === 429) return 'You have asked a lot in a short time. Wait a minute and try again.'
    if (error.code === 'ai_not_configured') return 'The AI service is not configured on this server.'
    const fields = Object.values(error.fieldErrors)
    if (fields.length > 0) return fields.join(' ')
  }
  return otherwise
}
