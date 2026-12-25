import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useSession } from '../auth/sessionContext'
import { abstentions, isOver, questionMaxLength, type AnswerRun, type AnswerSource } from './answer'

const pollMs = 1000

function explain(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 429) return 'You have asked a lot in a short time. Wait a minute and try again.'
    if (error.code === 'ai_not_configured') return 'The AI service is not configured on this server.'
    const fields = Object.values(error.fieldErrors)
    if (fields.length > 0) return fields.join(' ')
  }
  return 'The question could not be sent. Try again.'
}

export function AskPage() {
  const { read, write } = useSession()
  const [question, setQuestion] = useState('')
  const [error, setError] = useState<string>()
  const [failure, setFailure] = useState('')
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)
  const [asked, setAsked] = useState<{ id: string; question: string }>()
  const [run, setRun] = useState<AnswerRun>()
  // The answer could not be read. The run goes on in the server, so reading it again is enough.
  const [unread, setUnread] = useState(false)

  const id = asked?.id
  const over = !!run && isOver(run)

  useEffect(() => {
    if (!id || over || unread) return
    let stopped = false
    let timer: ReturnType<typeof setTimeout>

    const check = async () => {
      try {
        const current = await read<AnswerRun>(`/api/ai/runs/${id}`)
        if (stopped) return
        setRun(current)
        if (!isOver(current)) timer = setTimeout(check, pollMs)
      } catch {
        if (!stopped) setUnread(true)
      }
    }
    void check()

    return () => {
      stopped = true
      clearTimeout(timer)
    }
  }, [id, over, unread, read])

  const waiting = !!asked && !over && !unread

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting.current || waiting) return
    const text = question.trim()
    const invalid = !text
      ? 'Write a question first.'
      : text.length > questionMaxLength
        ? `Use at most ${questionMaxLength} characters. There are ${text.length}.`
        : undefined
    setError(invalid)
    setFailure('')
    if (invalid) return

    submitting.current = true
    setSending(true)
    try {
      const started = await write<{ id: string }>('/api/kb/answers', { question: text })
      setRun(undefined)
      setUnread(false)
      setAsked({ id: started.id, question: text })
    } catch (refused) {
      // The session notice explains the other case.
      if (!isSessionRejection(refused)) setFailure(explain(refused))
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold">Ask the knowledge base</h1>
        <p className="text-muted mt-1">
          An AI model answers from the help-desk documents only, and shows which ones it used. It can
          be wrong: check the sources before you rely on an answer.
        </p>
      </div>

      <form noValidate onSubmit={submit} className="card space-y-3">
        {failure && (
          <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
            {failure}
          </p>
        )}
        <Field
          label="Question"
          name="question"
          hint={`Up to ${questionMaxLength} characters.`}
          error={error}
        >
          {(control) => (
            <textarea
              {...control}
              rows={3}
              value={question}
              onChange={(event) => setQuestion(event.target.value)}
            />
          )}
        </Field>
        <button type="submit" className="button button-primary" disabled={sending || waiting}>
          {sending || waiting ? 'Working…' : 'Ask'}
        </button>
      </form>

      {/* Always present, so that a screen reader announces what appears inside. */}
      <div role="status" className="text-muted">
        {waiting && 'Looking for an answer. This can take a minute.'}
        {over && <span className="sr-only">The question has been processed.</span>}
      </div>

      {asked && unread && (
        <div className="card space-y-3">
          <p role="alert">The answer could not be loaded.</p>
          <button type="button" className="button" onClick={() => setUnread(false)}>
            Try again
          </button>
        </div>
      )}
      {asked && run && over && <Outcome question={asked.question} run={run} />}
    </div>
  )
}

function Outcome({ question, run }: { question: string; run: AnswerRun }) {
  const { result } = run

  return (
    <section aria-labelledby="answer-title" className="card space-y-4">
      <div>
        <h2 id="answer-title" className="text-lg font-semibold">
          {result?.answerable ? 'Answer' : 'No answer'}
        </h2>
        <p className="text-muted text-sm break-words">{question}</p>
      </div>
      {!result ? (
        <p>{run.error ?? 'The question could not be processed.'}</p>
      ) : !result.answerable ? (
        <p>{result.reason && abstentions[result.reason]}</p>
      ) : (
        <>
          <p className="break-words whitespace-pre-wrap">{result.answer}</p>
          <div className="space-y-2">
            <h3 className="font-semibold">Sources</h3>
            <ol className="space-y-2">
              {result.sources.map((source) => (
                <Source key={source.chunkId} source={source} />
              ))}
            </ol>
          </div>
        </>
      )}
    </section>
  )
}

function Source({ source }: { source: AnswerSource }) {
  const place = source.page ? `page ${source.page}` : source.heading

  return (
    <li className="border-line rounded-lg border p-3 text-sm">
      <details>
        <summary className="cursor-pointer break-words">
          <span className="font-medium">{source.title}</span>
          {place && <span className="text-muted"> · {place}</span>}
        </summary>
        <blockquote className="border-line mt-2 border-l-4 pl-3 break-words whitespace-pre-wrap">
          {source.text}
        </blockquote>
      </details>
    </li>
  )
}
