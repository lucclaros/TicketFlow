type ProblemBody = {
  title?: string
  code?: string
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly status: number
  readonly code?: string
  readonly fieldErrors: Record<string, string>

  constructor(status: number, body: ProblemBody = {}) {
    super(body.title ?? 'Something went wrong. Please try again.')
    this.status = status
    this.code = body.code
    this.fieldErrors = Object.fromEntries(
      Object.entries(body.errors ?? {}).map(([field, messages]) => [
        field.charAt(0).toLowerCase() + field.slice(1),
        messages.join(' '),
      ]),
    )
  }
}

export function isStaleToken(error: unknown) {
  return error instanceof ApiError && error.code === 'antiforgery_failed'
}

export async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, init)
  const text = await response.text()
  let body: unknown
  try {
    body = text ? JSON.parse(text) : undefined
  } catch {
    body = undefined
  }

  if (!response.ok) throw new ApiError(response.status, body as ProblemBody | undefined)
  return body as T
}

/**
 * Sends a write with the token of the account on screen. It never fetches a token or repeats the
 * request: either could run the action as an account the user has not seen.
 */
export function post<T = void>(url: string, token: string, payload?: unknown): Promise<T> {
  return request<T>(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': token },
    body: payload === undefined ? undefined : JSON.stringify(payload),
  })
}
