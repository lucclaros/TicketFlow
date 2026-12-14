export const minimumPasswordLength = 10

export type FieldErrors = Partial<Record<'email' | 'displayName' | 'password', string>>

export function validateEmail(email: string) {
  if (!email.trim()) return 'Enter your email.'
  if (!/^[^\s@]+@[^\s@]+$/.test(email.trim())) return 'Enter a valid email address.'
}

export function withoutEmpty(errors: FieldErrors): FieldErrors {
  return Object.fromEntries(Object.entries(errors).filter(([, message]) => message))
}

/** Moves focus to the first field with an error, so keyboard and screen reader users find it. */
export function focusFirstError(form: HTMLFormElement, errors: FieldErrors) {
  const invalid = Array.from(form.elements).find(
    (element) => element instanceof HTMLInputElement && element.name in errors,
  )
  if (invalid instanceof HTMLInputElement) invalid.focus()
}
