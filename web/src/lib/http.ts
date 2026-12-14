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

export async function post<T = void>(url: string, payload?: unknown): Promise<T> {
  const send = async () =>
    request<T>(url, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-XSRF-TOKEN': await getAntiforgeryToken(),
      },
      body: payload === undefined ? undefined : JSON.stringify(payload),
    })

  try {
    return await send()
  } catch (error) {
    // Another tab may have changed the session. The server rejected the request before running it,
    // so sending it once more with a fresh token is safe.
    if (error instanceof ApiError && error.code === 'antiforgery_failed') {
      resetAntiforgeryToken()
      return send()
    }
    throw error
  }
}
