import type { InputHTMLAttributes } from 'react'
import { Field } from './Field'

type Props = InputHTMLAttributes<HTMLInputElement> & {
  label: string
  name: string
  error?: string
  hint?: string
}

export function TextField({ label, name, error, hint, ...input }: Props) {
  return (
    <Field label={label} name={name} error={error} hint={hint}>
      {(control) => <input {...input} {...control} />}
    </Field>
  )
}
