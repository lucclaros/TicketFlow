import type { BrowserContext, TestInfo } from '@playwright/test'

/**
 * Records what the browser saw on the authentication endpoints: method, path and status, in order.
 * Bodies and headers are never read, so the log holds no credentials. It is attached to a failing
 * test to show whether a sign-in stalled before, during or after the server answered.
 */
export function watchAuthentication(context: BrowserContext, who: string) {
  const lines: string[] = []
  const t0 = Date.now()
  const stamp = () => `+${String(Date.now() - t0).padStart(6)}ms`
  const isAuth = (url: string) => new URL(url).pathname.startsWith('/api/auth/')

  context.on('request', (request) => {
    if (isAuth(request.url())) lines.push(`${stamp()} ${who} -> ${request.method()} ${new URL(request.url()).pathname}`)
  })
  context.on('response', (response) => {
    if (isAuth(response.url())) {
      lines.push(`${stamp()} ${who} <- ${response.request().method()} ${new URL(response.url()).pathname} ${response.status()}`)
    }
  })
  context.on('requestfailed', (request) => {
    if (isAuth(request.url())) {
      lines.push(`${stamp()} ${who} xx ${request.method()} ${new URL(request.url()).pathname} ${request.failure()?.errorText}`)
    }
  })

  return {
    lines,
    async attach(testInfo: TestInfo) {
      await testInfo.attach(`authentication-${who}.txt`, { body: lines.join('\n') || '(no requests)', contentType: 'text/plain' })
    },
  }
}
