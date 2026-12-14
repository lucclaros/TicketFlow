import type { ReactNode } from 'react'

type ControlProps = {
  id: string
  name: string
  className: string
  'aria-invalid'?: true
  'aria-describedby'?: string
}

type Props = {
  label: string
  name: string
  error?: string
  hint?: string
  /** Renders the control with the attributes that tie it to the label, hint and error. */
  children: (control: ControlProps) => ReactNode
}

export function Field({ label, name, error, hint, children }: Props) {
  const describedBy = [hint && `${name}-hint`, error && `${name}-error`].filter(Boolean).join(' ')

  return (
    <div className="space-y-1">
      <label htmlFor={name} className="text-sm font-medium">
        {label}
      </label>
      {children({
        id: name,
        name,
        className: 'input',
        'aria-invalid': error ? true : undefined,
        'aria-describedby': describedBy || undefined,
      })}
      {hint && (
        <p id={`${name}-hint`} className="text-muted text-sm">
          {hint}
        </p>
      )}
      {error && (
        <p id={`${name}-error`} className="text-danger text-sm">
          <span aria-hidden="true">! </span>
          {error}
        </p>
      )}
    </div>
  )
}
