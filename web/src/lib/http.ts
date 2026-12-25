type ProblemBody = {
  title?: string
  code?: string
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly status: number
  readonly code?: string
  readonly fieldErrors: Record<string, string>
  /** What the answer said, for the few codes that carry more than a title. */
  readonly body: object

  /** The account the server answered for, when it was signed in. */
  readonly account?: string

  constructor(status: number, body: ProblemBody = {}, account?: string) {
    super(body.title ?? 'Something went wrong. Please try again.')
    this.status = status
    this.account = account
    this.code = body.code
    this.body = body
    this.fieldErrors = Object.fromEntries(
      Object.entries(body.errors ?? {}).map(([field, messages]) => [
        field.charAt(0).toLowerCase() + field.slice(1),
        messages.join(' '),
      ]),
    )
  }
}

/**
 * Whether the server refused a request because of the session it came with: a token from another
 * account, no session any more, or an account without the permission the screen assumed.
 */
export function isSessionRejection(error: unknown) {
  if (!(error instanceof ApiError)) return false
  return (
    error.code === 'antiforgery_failed' ||
    // A refusal with a code is about the ticket; without one, about the account itself.
    (error.status === 403 && !error.code) ||
    (error.status === 401 && error.code !== 'invalid_credentials')
  )
}

/** Like {@link request}, and also tells which account the response was produced for. */
export async function send<T>(url: string, init?: RequestInit) {
  const response = await fetch(url, init)
  const account = response.headers.get('X-TicketFlow-Account') ?? undefined
  const text = await response.text()
  let body: unknown
  try {
    body = text ? JSON.parse(text) : undefined
  } catch {
    body = undefined
  }

  if (!response.ok) {
    throw new ApiError(response.status, body as ProblemBody | undefined, account)
  }
  return { body: body as T, account }
}

export async function request<T>(url: string, init?: RequestInit): Promise<T> {
  return (await send<T>(url, init)).body
}

export type WriteMethod = 'POST' | 'PUT' | 'DELETE'

/**
 * Sends a write with the token of the account on screen. It never fetches a token or repeats the
 * request: either could run the action as an account the user has not seen. A form keeps its own
 * content type, which the browser writes with the boundary of its parts.
 */
export function submit<T = void>(method: WriteMethod, url: string, token: string, payload?: unknown) {
  const headers = { 'X-XSRF-TOKEN': token }
  if (payload instanceof FormData) return request<T>(url, { method, headers, body: payload })
  return request<T>(url, {
    method,
    headers: { 'Content-Type': 'application/json', ...headers },
    body: payload === undefined ? undefined : JSON.stringify(payload),
  })
}
