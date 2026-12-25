import { useRef, useState, type FormEvent } from 'react'
import { Field } from '../../components/Field'
import { isSessionRejection } from '../../lib/http'
import { explainStart, useRun } from '../ai/run'
import { SourceList } from '../ai/SourceList'
import { useSession } from '../auth/sessionContext'
import { KnowledgeNav } from './KnowledgeNav'
import { abstentions, questionMaxLength, type AnswerRun } from './answer'

export function AskPage() {
  const { write } = useSession()
  const [question, setQuestion] = useState('')
  const [error, setError] = useState<string>()
  const [failure, setFailure] = useState('')
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)
  const [asked, setAsked] = useState<{ id: string; question: string }>()
  const { run, over, unread, waiting, retry } = useRun<AnswerRun>(asked?.id)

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
      setAsked({ id: started.id, question: text })
    } catch (refused) {
      // The session notice explains the other case.
      if (!isSessionRejection(refused)) setFailure(explainStart(refused, 'The question could not be sent. Try again.'))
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
      <KnowledgeNav />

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
          <button type="button" className="button" onClick={retry}>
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
            <SourceList sources={result.sources} />
          </div>
        </>
      )}
    </section>
  )
}
