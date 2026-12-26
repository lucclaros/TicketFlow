import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, user } from './fakeApi'

const text = 'Ticket 1 was escalated in TicketFlow: its priority is now Urgent.'
const notification = (status: string, rest = {}) => ({
  status,
  channel: 'Slack',
  text,
  createdAt: '2026-03-01T13:00:00Z',
  attempts: 1,
  nextAttemptAt: null,
  errorCode: null,
  error: null,
  sentAt: null,
  mayBeRepeated: false,
  ...rest,
})
const sent = notification('Sent', { sentAt: '2026-03-01T13:00:01Z' })

const run = (status: string) => ({
  id: 'run-1',
  kind: 'Triage',
  status: 'Succeeded',
  requestedByName: 'Cory',
  createdAt: '2026-03-01T13:00:00Z',
  error: null,
  result: { summary: 'Done.', stopped: null, readStaffDocuments: false, readOtherTickets: false, sources: [] },
  steps: [],
  usage: { calls: 1, failedCalls: 0, inputTokens: 1, outputTokens: 1, cost: 0 },
  proposals: [
    {
      id: 'p1',
      kind: 'Escalate',
      payload: { reason: 'Many people.' },
      rationale: 'Urgent.',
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

async function open(notifications: (Record<string, unknown> | null)[], ...runs: Record<string, unknown>[]) {
  const api = fakeApi({ signedIn: true })
  const stored = api.addTicket(user, { title: 'Export', description: 'It fails.', priority: 'High' })
  api.switchAccount(other)
  api.setNotifications(...notifications)
  if (runs.length > 0) {
    api.setTicketRuns({ id: 'run-1', kind: 'Triage', status: 'Succeeded' })
    api.setAnswers(...runs)
  }
  renderAt('/tickets/ticket-1')
  await screen.findByRole('region', { name: 'AI agent' })
  return { api, stored }
}

const name = 'Escalation notification'
const section = async () => within(await screen.findByRole('region', { name }))

describe('Escalation notification', () => {
  it('appears when an escalation is approved, and follows it until it is sent', async () => {
    const { api, stored } = await open(
      [null, notification('Queued', { attempts: 0 }), sent],
      run('Pending'),
      run('Executed'),
    )
    api.onDecision((id) => ({ status: 200, body: { proposal: { id }, ticket: api.details(stored) } }))
    const approve = 'Approve: Escalate it: Urgent priority, and an internal note with the reason'
    await screen.findByRole('button', { name: approve })
    expect(screen.queryByRole('region', { name })).toBeNull()

    click(approve)

    expect((await section()).getByText('Being sent to Slack…')).toBeTruthy()
    expect(await screen.findByText(/^Sent to Slack,/, undefined, { timeout: 4000 })).toBeTruthy()
    expect((await section()).queryByText(/more than once/)).toBeNull()
    expect((await section()).getByText(text)).toBeTruthy()
  })

  it.each([
    [{ channel: 'Slack', demo: false }, 'Approving it also announces it on Slack, without this reason.'],
    [
      { channel: 'Discord', demo: true },
      'Demo mode: approving it keeps the message for Discord. Nothing is sent.',
    ],
    [null, null],
  ])('tells the approver beforehand: %#', async (announcement, expected) => {
    const { api } = await open([null], run('Pending'))
    cleanup()
    api.setAnnouncement(announcement)
    api.setAnswers(run('Pending'))
    renderAt('/tickets/ticket-1')
    await screen.findByText('Many people.')
    if (expected) expect(await screen.findByText(expected)).toBeTruthy()
    else expect(screen.queryByText(/announces it|Nothing is sent/)).toBeNull()
  })

  it.each([
    [notification('Demo', { channel: 'Discord' }), 'Demo: nothing was sent to Discord, and nobody was told.'],
    [
      notification('Unconfirmed', { error: 'No answer.' }),
      'It may not have arrived on Slack. No answer. Tell the team yourself.',
    ],
    [
      notification('Failed', { error: 'Refused.' }),
      'It was not sent to Slack. Refused. Tell the team yourself.',
    ],
    [
      notification('Queued', { error: 'No answer.', nextAttemptAt: '2026-03-01T14:00:00Z' }),
      /^Not confirmed by Slack yet\. No answer\. Next attempt: /,
    ],
    [notification('Queued', { error: 'Off.' }), 'Not confirmed by Slack yet. Off.'],
    [{ ...sent, mayBeRepeated: true }, /^Sent to Slack, .*It may be there more than once/],
  ])('says how it stands: %#', async (value, expected) => {
    await open([value])
    const status = (await section()).getByRole('status')
    expect(status.textContent).toMatch(expected)
    if (value.status !== 'Sent') expect(status.textContent).not.toMatch(/^Sent/)
  })

  it('is not there for most tickets, nor for a requester', async () => {
    const { api } = await open([null])
    await waitFor(() =>
      expect(api.calls.some((c) => c.url.endsWith('/escalation-notification'))).toBe(true),
    )
    expect(screen.queryByRole('region', { name })).toBeNull()

    cleanup()
    api.switchAccount(user)
    const before = api.calls.length
    renderAt('/tickets/ticket-1')
    await screen.findByRole('heading', { name: /Export/ })
    expect(api.calls.slice(before).filter((c) => c.url.includes('notification'))).toEqual([])
  })
})
