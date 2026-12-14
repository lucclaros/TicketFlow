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

let antiforgeryToken: Promise<string> | null = null

/** The token is bound to the signed-in user, so it must be discarded when the session changes. */
export function resetAntiforgeryToken() {
  antiforgeryToken = null
}

/**
 * Requests the token as soon as the session is known, so that it belongs to the account on screen.
 * If another tab changes the account, the next write is then rejected instead of running as that account.
 */
export function renewAntiforgeryToken() {
  resetAntiforgeryToken()
  // A failure here is reported by the write that needs the token.
  getAntiforgeryToken().catch(() => {})
}

export function isStaleToken(error: unknown) {
  return error instanceof ApiError && error.code === 'antiforgery_failed'
}

function getAntiforgeryToken() {
  antiforgeryToken ??= request<{ token: string }>('/api/auth/antiforgery').then(
    (body) => body.token,
    (error: unknown) => {
      antiforgeryToken = null
      throw error
    },
  )
  return antiforgeryToken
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

/** Writes are never repeated automatically: the account may no longer be the one the user saw. */
export async function post<T = void>(url: string, payload?: unknown): Promise<T> {
  const token = await getAntiforgeryToken()

  try {
    return await request<T>(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': token },
      body: payload === undefined ? undefined : JSON.stringify(payload),
    })
  } catch (error) {
    if (isStaleToken(error)) resetAntiforgeryToken()
    throw error
  }
}
