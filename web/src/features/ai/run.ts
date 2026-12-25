import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useSession } from '../auth/sessionContext'

export type RunStatus = 'Queued' | 'Running' | 'Succeeded' | 'Failed'

/** What every AI run has, whatever its kind. */
export type Run = { id: string; status: RunStatus; error: string | null }

export type RunKind = 'Analyze' | 'Answer' | 'Triage'

export const kindNames: Record<RunKind, string> = {
  Analyze: 'Analysis',
  Answer: 'Question',
  Triage: 'Agent',
}

/** A run in a list. An answer run has a question, and the others a ticket. */
export type RunSummary = {
  id: string
  kind: RunKind
  status: RunStatus
  requestedByName: string
  createdAt: string
  ticketId: string | null
  ticketNumber: number | null
  question: string | null
}

/** Deterministic steps are code; model steps are the model's decisions. */
export type RunStep = {
  ordinal: number
  kind: 'Deterministic' | 'Model'
  summary: string
}

/** In US dollars. A paid call can cost less than what four decimals show, and must not look free. */
export const formatCost = (cost: number) =>
  cost > 0 && cost < 0.0001 ? '<$0.0001' : `$${cost.toFixed(4)}`

/** The calls include the failed ones. */
export type RunUsage = {
  calls: number
  failedCalls: number
  inputTokens: number
  outputTokens: number
  cost: number
}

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

  // Only for the run on screen: a slower answer about another one is dropped.
  const shown = useRef(id)
  useEffect(() => {
    shown.current = id
  }, [id])

  /** Reads a finished run once more, since what it proposed can change. Resolves to false on failure. */
  const refresh = useCallback(async () => {
    if (!id) return true
    try {
      const next = await read<T>(`/api/ai/runs/${id}`)
      if (shown.current === id) setState({ id, run: next, unread: false })
      return true
    } catch {
      return false
    }
  }, [id, read])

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
    refresh,
  }
}

/** What the page needs of the list of a ticket's runs. */
export type RunList = {
  data?: RunSummary[]
  error?: unknown
  loading: boolean
  reload: () => Promise<boolean>
  retry: () => void
}

/** The latest run of a kind on a ticket, whoever asked for it, and how to start another one. */
export function useTicketRun<T extends Run>(
  ticketId: string,
  kind: RunKind,
  runs: RunList,
  refused: string,
) {
  const { write } = useSession()
  const [started, setStarted] = useState<string>()
  const [failure, setFailure] = useState('')
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second click cannot slip in before the screen updates.
  const submitting = useRef(false)

  const followed = useRun<T>(started ?? runs.data?.find((run) => run.kind === kind)?.id)
  const { waiting, over } = followed

  // The list says that the run is going on until it is read again.
  const { reload } = runs
  useEffect(() => {
    if (started && over) void reload()
  }, [started, over, reload])

  const start = async () => {
    if (submitting.current || waiting) return
    submitting.current = true
    setSending(true)
    setFailure('')
    try {
      setStarted((await write<{ id: string }>(`/api/tickets/${ticketId}/ai/runs`, { kind })).id)
      void reload()
    } catch (error) {
      // The session notice explains the other case.
      if (!isSessionRejection(error)) setFailure(explainStart(error, refused))
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  const unlisted = !started && !runs.data && runs.error !== undefined
  return {
    ...followed,
    start,
    failure,
    busy: sending || waiting,
    disabled: sending || waiting || runs.loading,
    unread: followed.unread || unlisted,
    retry: followed.unread ? followed.retry : runs.retry,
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
