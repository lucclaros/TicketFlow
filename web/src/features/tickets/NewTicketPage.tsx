import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { Field } from '../../components/Field'
import { LoadError, Loading } from '../../components/LoadState'
import { TextField } from '../../components/TextField'
import { ApiError, isSessionRejection } from '../../lib/http'
import { useResource } from '../../lib/useResource'
import { useSession } from '../auth/sessionContext'
import { focusFirstError, withoutEmpty, type FieldErrors } from '../auth/validation'
import {
  descriptionMaxLength,
  priorities,
  titleMaxLength,
  type Category,
  type Ticket,
} from './ticket'

function textError(value: string, maxLength: number, missing: string) {
  if (!value) return missing
  if (value.length > maxLength) {
    return `Use at most ${maxLength} characters. There are ${value.length}.`
  }
}

export function NewTicketPage() {
  const { loading, data, retry } = useResource<Category[]>('/api/categories')

  return (
    <div className="space-y-4">
      <h1 className="text-2xl font-semibold">New ticket</h1>
      {loading ? (
        <Loading label="Loading the form…" />
      ) : !data ? (
        <LoadError message="The categories could not be loaded." onRetry={retry} />
      ) : data.length === 0 ? (
        <p className="card">No categories are available, so tickets cannot be created right now.</p>
      ) : (
        <TicketForm categories={data} />
      )}
    </div>
  )
}

function TicketForm({ categories }: { categories: Category[] }) {
  const { write } = useSession()
  const navigate = useNavigate()
  const [errors, setErrors] = useState<FieldErrors>({})
  const [failure, setFailure] = useState('')
  const [submitting, setSubmitting] = useState(false)

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const title = String(data.get('title')).trim()
    const description = String(data.get('description')).trim()
    const categoryId = Number(data.get('categoryId'))
    const priority = String(data.get('priority'))

    const found = withoutEmpty({
      title: textError(title, titleMaxLength, 'Enter a title.'),
      categoryId: categoryId ? undefined : 'Choose a category.',
      description: textError(description, descriptionMaxLength, 'Describe the problem.'),
    })
    setErrors(found)
    setFailure('')
    if (Object.keys(found).length > 0) return focusFirstError(form, found)

    setSubmitting(true)
    try {
      const ticket = await write<Ticket>('/api/tickets', {
        title,
        description,
        categoryId,
        priority,
      })
      navigate(`/tickets/${ticket.id}`, { state: { created: true } })
    } catch (error) {
      setSubmitting(false)
      // The session notice explains this case, and the draft stays for the same account.
      if (isSessionRejection(error)) return
      if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        setErrors(error.fieldErrors)
      } else {
        setFailure('The ticket could not be confirmed. Check your tickets before sending it again.')
      }
    }
  }

  return (
    <form noValidate onSubmit={submit} className="card space-y-4">
      {failure && (
        <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
          {failure}
        </p>
      )}
      <TextField
        label="Title"
        name="title"
        autoComplete="off"
        hint={`Up to ${titleMaxLength} characters.`}
        error={errors.title}
      />
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Category" name="categoryId" error={errors.categoryId}>
          {(control) => (
            <select {...control} defaultValue="">
              <option value="" disabled>
                Choose a category
              </option>
              {categories.map((category) => (
                <option key={category.id} value={category.id}>
                  {category.name}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Priority" name="priority" error={errors.priority}>
          {(control) => (
            <select {...control} defaultValue="Medium">
              {priorities.map((priority) => (
                <option key={priority} value={priority}>
                  {priority}
                </option>
              ))}
            </select>
          )}
        </Field>
      </div>
      <Field
        label="Description"
        name="description"
        hint={`Up to ${descriptionMaxLength} characters.`}
        error={errors.description}
      >
        {(control) => <textarea {...control} rows={8} />}
      </Field>
      <button type="submit" className="button button-primary" disabled={submitting}>
        {submitting ? 'Creating ticket…' : 'Create ticket'}
      </button>
    </form>
  )
}
