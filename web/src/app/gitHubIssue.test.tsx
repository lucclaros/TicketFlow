import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, user } from './fakeApi'

const body = 'The export fails.\n\n<!-- ticketflow ticket=1 issue=2 -->'
const issue = (status: string, rest = {}) => ({
  status,
  repository: 'example/app',
  title: 'Export fails',
  body,
  label: 'ticketflow',
  approvedByName: 'Bea',
  approvedAt: '2026-03-01T13:00:00Z',
  attempts: 1,
  nextAttemptAt: null,
  errorCode: null,
  error: null,
  number: null,
  url: null,
  isClosed: false,
  ...rest,
})
const created = issue('Created', { number: 12, url: 'https://github.com/example/app/issues/12' })

const run = (demo: boolean, status = 'Pending') => ({
  id: 'run-1',
  kind: 'Triage',
  status: 'Succeeded',
  requestedByName: 'Cory',
  createdAt: '2026-03-01T13:00:00Z',
  error: null,
  result: { summary: 'Done.', stopped: null, readStaffDocuments: true, readOtherTickets: true, sources: [] },
  steps: [],
  usage: { calls: 1, failedCalls: 0, inputTokens: 1, outputTokens: 1, cost: 0 },
  proposals: [
    {
      id: 'p1',
      kind: 'GitHubIssue',
      payload: { title: 'Export fails', body, repository: 'example/app', label: 'ticketflow', demo },
      rationale: 'A fault.',
      status,
      decidedByName: status === 'Pending' ? null : 'Bea',
      decidedAt: null,
    },
  ],
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function open(issues: (Record<string, unknown> | null)[], ...runs: Record<string, unknown>[]) {
  const api = fakeApi({ signedIn: true })
  api.addTicket(user, { title: 'Export', description: 'It fails.', priority: 'High' })
  api.switchAccount(other)
  api.setGitHubIssues(...issues)
  if (runs.length > 0) {
    api.setTicketRuns({ id: 'run-1', kind: 'Triage', status: 'Succeeded' })
    api.setAnswers(...runs)
  }
  renderAt('/tickets/ticket-1')
  await screen.findByRole('region', { name: 'AI agent' })
  return api
}

const section = async () => within(await screen.findByRole('region', { name: 'GitHub issue' }))

describe('GitHub issue', () => {
  it('shows the approver the whole text and where it goes, and then follows it', async () => {
    const sending = issue('Queued', { attempts: 0 })
    const api = await open([null, sending, created], run(false), run(false, 'Executed'))
    api.onDecision((id) => ({ status: 200, body: { proposal: { id }, ticket: undefined } }))
    const panel = within(screen.getByRole('region', { name: 'AI agent' }))

    expect(await panel.findByText('Create a GitHub issue in example/app')).toBeTruthy()
    expect(panel.getByText(/sends exactly this text to example\/app on GitHub/)).toBeTruthy()
    expect(panel.getAllByRole('blockquote')[0].textContent).toBe(`Export fails\n\n${body}`)
    expect(panel.getByText('Label: ticketflow')).toBeTruthy()
    expect(panel.getByText(/repeats nothing from them/).textContent).toContain('the issue')
    expect(screen.queryByRole('region', { name: 'GitHub issue' })).toBeNull()

    click('Approve: Create a GitHub issue in example/app')
    expect(await panel.findByText(/It goes to GitHub now: see “GitHub issue” below/)).toBeTruthy()
  })

  it('follows an issue until it is on GitHub', async () => {
    await open([issue('Queued', { attempts: 0 }), created])
    expect((await section()).getByText('Being sent to example/app…')).toBeTruthy()
    const link = await screen.findByRole('link', { name: 'example/app #12' }, { timeout: 4000 })
    expect(link.getAttribute('href')).toBe('https://github.com/example/app/issues/12')
    expect((await section()).getByText(/open on GitHub/)).toBeTruthy()
  })

  it('never shows a demo issue as a real one', async () => {
    await open([issue('Demo')], run(true))
    const shown = await section()
    expect(shown.getByText('Demo: nothing was sent to GitHub, and this issue does not exist.')).toBeTruthy()
    expect(shown.getByText('What would have been sent')).toBeTruthy()
    expect(shown.queryByRole('link')).toBeNull()
    expect(await screen.findByText('Create a GitHub issue in example/app (demo: nothing is sent)')).toBeTruthy()
    expect(screen.getByText(/approving it only keeps this text/)).toBeTruthy()
  })

  it.each([
    [issue('Unconfirmed', { error: 'No answer.' }), /It may exist.*Look for it in example\/app/],
    [issue('Failed', { error: 'Refused.' }), /It was not created in example\/app\. Refused\./],
    [
      issue('Queued', { error: 'No answer.', nextAttemptAt: '2026-03-01T14:00:00Z' }),
      /Not in example\/app yet\. No answer\. Next attempt/,
    ],
    [issue('Created', { number: 3, url: 'https://github.com/x', isClosed: true }), /closed on GitHub/],
  ])('says how it stands: %#', async (value, text) => {
    await open([value])
    expect((await section()).getByText(text)).toBeTruthy()
  })

  it('is not there for most tickets, nor for a requester', async () => {
    const api = await open([null])
    await waitFor(() => expect(api.calls.some((c) => c.url.endsWith('/github-issue'))).toBe(true))
    expect(screen.queryByRole('region', { name: 'GitHub issue' })).toBeNull()

    cleanup()
    api.switchAccount(user)
    const before = api.calls.length
    renderAt('/tickets/ticket-1')
    await screen.findByRole('heading', { name: /Export/ })
    expect(api.calls.slice(before).filter((c) => c.url.includes('github'))).toEqual([])
  })
})
