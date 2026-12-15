import { useState, type FormEvent } from 'react'
import { Link, useLocation } from 'react-router'
import { TextField } from '../../components/TextField'
import { ApiError, isSessionRejection } from '../../lib/http'
import { AuthLayout } from './AuthLayout'
import { useSession } from './sessionContext'
import { focusFirstError, validateEmail, withoutEmpty, type FieldErrors } from './validation'

export function SignInPage() {
  const { signIn } = useSession()
  const state = useLocation().state as { registeredEmail?: string } | null
  const [errors, setErrors] = useState<FieldErrors>({})
  const [failure, setFailure] = useState('')
  const [submitting, setSubmitting] = useState(false)

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const email = String(data.get('email'))
    const password = String(data.get('password'))

    const found = withoutEmpty({
      email: validateEmail(email),
      password: password ? undefined : 'Enter your password.',
    })
    setErrors(found)
    setFailure('')
    if (Object.keys(found).length > 0) return focusFirstError(form, found)

    setSubmitting(true)
    try {
      // On success the route guard replaces this page.
      if (!(await signIn(email, password))) {
        setSubmitting(false)
        setFailure('Your session could not be confirmed after signing in. Try again.')
      }
    } catch (error) {
      setSubmitting(false)
      // The session notice explains this case.
      if (isSessionRejection(error)) return
      setFailure(
        error instanceof ApiError && error.status === 429
          ? 'Too many attempts. Wait a minute and try again.'
          : error instanceof ApiError
            ? error.message
            : 'The server could not be reached. Check your connection and try again.',
      )
    }
  }

  return (
    <AuthLayout title="Sign in">
      {state?.registeredEmail && (
        <p role="status" className="border-accent rounded-lg border p-3 text-sm">
          Account created. Sign in to continue.
        </p>
      )}
      <form noValidate onSubmit={submit} className="space-y-4">
        {failure && (
          <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
            {failure}
          </p>
        )}
        <TextField
          label="Email"
          name="email"
          type="email"
          autoComplete="username"
          defaultValue={state?.registeredEmail}
          error={errors.email}
        />
        <TextField
          label="Password"
          name="password"
          type="password"
          autoComplete="current-password"
          error={errors.password}
        />
        <button type="submit" className="button button-primary w-full" disabled={submitting}>
          {submitting ? 'Signing in…' : 'Sign in'}
        </button>
      </form>
      <p className="text-muted text-sm">
        New here?{' '}
        <Link className="text-accent underline" to="/register">
          Create an account
        </Link>
      </p>
    </AuthLayout>
  )
}
