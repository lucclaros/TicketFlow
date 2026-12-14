import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { TextField } from '../../components/TextField'
import { ApiError, isSessionRejection } from '../../lib/http'
import { AuthLayout } from './AuthLayout'
import { useSession } from './sessionContext'
import {
  focusFirstError,
  minimumPasswordLength,
  validateEmail,
  withoutEmpty,
  type FieldErrors,
} from './validation'

export function RegisterPage() {
  const navigate = useNavigate()
  const { register } = useSession()
  const [errors, setErrors] = useState<FieldErrors>({})
  const [failure, setFailure] = useState('')
  const [submitting, setSubmitting] = useState(false)

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const displayName = String(data.get('displayName')).trim()
    const email = String(data.get('email')).trim()
    const password = String(data.get('password'))

    const found = withoutEmpty({
      displayName: displayName ? undefined : 'Enter your name.',
      email: validateEmail(email),
      password:
        password.length >= minimumPasswordLength
          ? undefined
          : `Use at least ${minimumPasswordLength} characters.`,
    })
    setErrors(found)
    setFailure('')
    if (Object.keys(found).length > 0) return focusFirstError(form, found)

    setSubmitting(true)
    try {
      await register({ email, displayName, password })
      navigate('/sign-in', { replace: true, state: { registeredEmail: email } })
    } catch (error) {
      setSubmitting(false)
      // The session notice explains this case.
      if (isSessionRejection(error)) return
      if (error instanceof ApiError && error.code === 'email_taken') {
        setErrors({ email: error.message })
      } else if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        setErrors(error.fieldErrors)
      } else if (error instanceof ApiError && error.status === 429) {
        setFailure('Too many attempts. Wait a minute and try again.')
      } else {
        setFailure('The account could not be created. Please try again.')
      }
    }
  }

  return (
    <AuthLayout title="Create an account">
      <form noValidate onSubmit={submit} className="space-y-4">
        {failure && (
          <p role="alert" className="border-danger text-danger rounded-lg border p-3 text-sm">
            {failure}
          </p>
        )}
        <TextField
          label="Name"
          name="displayName"
          autoComplete="name"
          maxLength={100}
          error={errors.displayName}
        />
        <TextField
          label="Email"
          name="email"
          type="email"
          autoComplete="email"
          maxLength={256}
          error={errors.email}
        />
        <TextField
          label="Password"
          name="password"
          type="password"
          autoComplete="new-password"
          maxLength={128}
          hint={`At least ${minimumPasswordLength} characters.`}
          error={errors.password}
        />
        <button type="submit" className="button button-primary w-full" disabled={submitting}>
          {submitting ? 'Creating account…' : 'Create account'}
        </button>
      </form>
      <p className="text-muted text-sm">
        Already registered?{' '}
        <Link className="text-accent underline" to="/sign-in">
          Sign in
        </Link>
      </p>
    </AuthLayout>
  )
}
