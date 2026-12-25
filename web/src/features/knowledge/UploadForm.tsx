import { useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { Field } from '../../components/Field'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useSession } from '../auth/sessionContext'
import {
  audienceNames,
  fileSize,
  fileTypes,
  maxFileBytes,
  titleMaxLength,
  type Audience,
  type KbDocument,
} from './document'

type Duplicate = { documentId?: string; documentTitle?: string }

/** Adds a document. For administrators. */
export function UploadForm({ onAdded }: { onAdded: () => Promise<boolean> }) {
  const { write } = useSession()
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [failure, setFailure] = useState('')
  const [duplicate, setDuplicate] = useState<Duplicate>()
  const [added, setAdded] = useState('')
  const [sending, setSending] = useState(false)
  // Set at once, unlike state, so a second submit cannot slip in before the screen updates.
  const submitting = useRef(false)
  const chosen = useRef<HTMLInputElement>(null)

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting.current) return
    const form = event.currentTarget
    const data = new FormData(form)
    const file = chosen.current?.files?.[0]
    const title = (data.get('title') as string).trim()

    const invalid: Record<string, string> = {}
    if (!file) invalid.file = 'Choose a file.'
    else if (file.size === 0) invalid.file = 'The file is empty.'
    else if (file.size > maxFileBytes) invalid.file = `The file has ${fileSize(file.size)}. The limit is 5 MB.`
    if (title.length > titleMaxLength) invalid.title = `Use at most ${titleMaxLength} characters.`
    setErrors(invalid)
    setFailure('')
    setDuplicate(undefined)
    setAdded('')
    if (!file || Object.keys(invalid).length > 0) return
    data.set('file', file)

    submitting.current = true
    setSending(true)
    try {
      const document = await write<KbDocument>('/api/kb/documents', data)
      form.reset()
      setAdded(document.title)
      await onAdded()
    } catch (error) {
      // The session notice explains this case.
      if (isSessionRejection(error)) return
      if (error instanceof ApiError && error.code === 'kb_document_duplicate') {
        setDuplicate(error.body as Duplicate)
      } else if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        setErrors(error.fieldErrors)
      } else {
        setFailure('The document could not be added. Try again.')
      }
    } finally {
      submitting.current = false
      setSending(false)
    }
  }

  return (
    <form noValidate onSubmit={submit} aria-labelledby="upload-heading" className="card space-y-4">
      <h2 id="upload-heading" className="text-lg font-semibold">
        Add a document
      </h2>
      <Field
        label="File"
        name="file"
        hint="Markdown, text or PDF, up to 5 MB."
        error={errors.file}
      >
        {(control) => <input {...control} ref={chosen} type="file" accept={fileTypes} />}
      </Field>
      <Field
        label="Title (optional)"
        name="title"
        hint="The file’s name if you leave it empty."
        error={errors.title}
      >
        {(control) => <input {...control} type="text" autoComplete="off" />}
      </Field>
      <Field
        label="Who can read it"
        name="audience"
        hint="The AI uses a document only for people who can read it."
        error={errors.audience}
      >
        {(control) => (
          <select {...control} defaultValue="Staff">
            {(Object.keys(audienceNames) as Audience[]).map((audience) => (
              <option key={audience} value={audience}>
                {audienceNames[audience]}
              </option>
            ))}
          </select>
        )}
      </Field>
      <button type="submit" className="button button-primary" disabled={sending}>
        {sending ? 'Adding…' : 'Add document'}
      </button>
      {/* Below the button, which must not move while somebody clicks it. */}
      {(failure || duplicate) && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm break-words">
          {failure || 'The same file is already in the knowledge base'}
          {duplicate?.documentId ? (
            <>
              {': '}
              <Link className="underline" to={`/knowledge/documents/${duplicate.documentId}`}>
                {duplicate.documentTitle}
              </Link>
              .
            </>
          ) : (
            duplicate && '.'
          )}
        </p>
      )}
      {/* Always present, so that a screen reader announces what appears inside. */}
      <div role="status" className="text-sm break-words">
        {added && `Added: ${added}. It can be used once it is indexed.`}
      </div>
    </form>
  )
}
