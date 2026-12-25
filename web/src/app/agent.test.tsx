import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, user } from './fakeApi'

const ticket = { title: 'VPN drops', description: 'Every ten minutes.', priority: 'High' }
const proposal = (id: string, kind: string, payload: object, rest = {}) => ({
  id,
  kind,
  payload,
  rationale: `Because of ${id}.`,
  status: 'Pending',
  decidedByName: null,
  decidedAt: null,
  ...rest,
})
const note = proposal('p1', 'InternalNote', { body: 'Update <b>the</b> client.' })
const all = [
  proposal('p0', 'Classify', { categoryId: 3, category: 'Network', priority: 'Urgent' }),
  proposal('p2', 'Assign', { assigneeId: '2', assigneeName: 'Bea' }),
  proposal('p3', 'Status', { status: 'Resolved', comment: 'It is fixed.' }),
  note,
  proposal('p4', 'Escalate', { reason: 'Many people.' }),
]
const result = {
  summary: 'I assigned it to Bea.',
  stopped: null,
  readStaffDocuments: false,
  readOtherTickets: false,
  sources: [],
}
const run = (proposals: object[] = all, rest: object = {}, status = 'Succeeded') => ({
  id: 'run-1',
  kind: 'Triage',
  status,
  requestedByName: 'Cory',
  createdAt: '2026-03-01T13:00:00Z',
  error: null,
  result: status === 'Succeeded' ? { ...result, ...rest } : null,
  steps: [
    { ordinal: 0, kind: 'Model', summary: 'fake-chat chose: search_tickets.' },
    { ordinal: 1, kind: 'Deterministic', summary: 'Searched the tickets for "VPN".' },
  ],
  usage: { calls: 3, failedCalls: 1, inputTokens: 4200, outputTokens: 150, cost: 0.00002 },
  proposals,
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/** Bea, the ticket's agent, looking at Ana's ticket, on which the agent has worked. */
async function open(...runs: Record<string, unknown>[]) {
  const api = fakeApi({ signedIn: true })
  const stored = api.addTicket(user, ticket)
  api.assignAsSomeoneElse(stored, other)
  api.switchAccount(other)
  if (runs.length > 0) {
    api.setTicketRuns({ id: 'run-1', kind: 'Triage', status: 'Succeeded' })
    api.setAnswers(...runs)
  }
  renderAt('/tickets/ticket-1')
  const panel = within(await screen.findByRole('region', { name: 'AI agent' }))
  if (runs.length > 0) await panel.findByText('Proposed actions')
  return { api, stored, panel }
}

const button = (name: string | RegExp) => screen.getByRole('button', { name }) as HTMLButtonElement
const refused = (status: number, code: string, title = 'The server says why.') => () => ({
  status,
  body: { code, title },
})

describe('AI agent', () => {
  it('starts on request and shows what it proposes before its own words', async () => {
    const { api, panel } = await open()
    api.setAnswers(run([], {}, 'Running'), run())
    await waitFor(() => expect(button('Ask the agent').disabled).toBe(false))

    click('Ask the agent')

    expect(await panel.findByText(/The agent is working/)).toBeDefined()
    expect(button('Working…').disabled).toBe(true)
    const actions = await panel.findByText('Proposed actions', {}, { timeout: 3000 })
    for (const text of [
      'Classify it as Network, Urgent priority',
      'Assign it to Bea',
      'Change the status to Resolved',
      'It is fixed.',
      'Add an internal note',
      'Many people.',
      'Because of p2.',
    ]) {
      expect(panel.getByText(text)).toBeDefined()
    }
    // The model's text is text, never markup.
    expect(panel.getByText('Update <b>the</b> client.')).toBeDefined()
    const words = panel.getByText('In the agent’s words')
    expect(actions.compareDocumentPosition(words)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
    expect(panel.getByText(/Only the actions listed above were proposed/)).toBeDefined()
    expect(api.writes()).toMatchObject([
      { url: '/api/tickets/ticket-1/ai/runs', body: { kind: 'Triage' } },
    ])
  })

  it('is not there for requesters, whose page asks for no run', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    renderAt('/tickets/ticket-1')
    await screen.findByLabelText('New comment')

    expect(screen.queryByRole('region', { name: 'AI agent' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'AI runs' })).toBeNull()
    expect(api.calls.some((call) => call.url.includes('/ai/'))).toBe(false)
  })

  it('approves once however fast it is clicked, and shows the ticket and the note', async () => {
    const { api, stored, panel } = await open(
      run([note]),
      run([{ ...note, status: 'Executed', decidedByName: 'Bea', decidedAt: '2026-03-01T14:00:00Z' }]),
    )
    api.onDecision(() => {
      stored.body.priority = 'Urgent'
      stored.version++
      stored.notes.push({
        id: 'note-1',
        authorName: 'Bea',
        body: 'From the agent.',
        createdAt: '2026-03-01T14:00:00Z',
        aiRunId: 'run-1',
      })
      return { status: 200, body: { proposal: note, ticket: api.details(stored) } }
    })

    const approve = button('Approve: Add an internal note')
    approve.click()
    approve.click()

    const outcome = await panel.findByText('Approved and done: Add an internal note.')
    await waitFor(() => expect(document.activeElement).toBe(outcome))
    expect(api.writes()).toMatchObject([{ url: '/api/ai/proposals/p1/approve' }])
    expect(panel.getByText(/Approved by Bea/)).toBeDefined()
    expect(screen.queryByRole('button', { name: /^(Approve|Reject)/ })).toBeNull()
    expect(screen.getByText('Urgent priority')).toBeDefined()
    // Whoever reads the note later knows who wrote it (R-016-1).
    const written = (await screen.findByText('From the agent.')).closest('li')!
    expect(written.textContent).toContain('Bea approved this note, written by the AI agent')
  })

  it('rejects without touching the ticket', async () => {
    const { api, stored, panel } = await open(
      run([note]),
      run([{ ...note, status: 'Rejected', decidedByName: 'Bea', decidedAt: '2026-03-01T14:00:00Z' }]),
    )
    api.onDecision(() => ({ status: 200, body: note }))

    click('Reject: Add an internal note')

    expect(await panel.findByText('Rejected: Add an internal note.')).toBeDefined()
    expect(panel.getByText(/Rejected by Bea/)).toBeDefined()
    expect(api.writes()).toMatchObject([{ url: '/api/ai/proposals/p1/reject' }])
    expect(stored.version).toBe(2)
  })

  it.each([
    [409, 'proposal_stale', 'Stale', /ticket changed after the agent read it/],
    [409, 'proposal_expired', 'Expired', /nobody decided on this proposal in time/],
    [409, 'proposal_decided', 'Executed', /already decided.*You changed nothing/],
  ])('explains %s %s, and offers nothing more', async (status, code, becomes, message) => {
    const { api, stored, panel } = await open(
      run([note]),
      run([{ ...note, status: becomes, decidedByName: 'Cory' }]),
    )
    api.onDecision(() => {
      stored.body.title = 'Changed by Cory'
      return refused(status, code)()
    })

    click('Approve: Add an internal note')

    expect((await panel.findByRole('alert')).textContent).toMatch(message)
    expect(screen.queryByRole('button', { name: /^(Approve|Reject)/ })).toBeNull()
    // The ticket was read again too.
    expect(screen.getByRole('heading', { name: '#1 Changed by Cory' })).toBeDefined()
  })

  it.each([
    [403, 'action_not_allowed', /You cannot do this.*someone who can. The server says why/],
    [409, 'proposal_not_possible', /still waiting. The server says why/],
  ])('leaves the proposal waiting after a %s %s', async (status, code, message) => {
    const { api, panel } = await open(run([note]))
    api.onDecision(refused(status, code))

    click('Approve: Add an internal note')

    expect((await panel.findByRole('alert')).textContent).toMatch(message)
    await waitFor(() => expect(button('Approve: Add an internal note').disabled).toBe(false))
    expect(api.writes()).toHaveLength(1)
  })

  it('says so when the page could not be updated after a refusal', async () => {
    const { api, panel } = await open(run([note]))
    api.onDecision(() => {
      api.setDataAvailable(false)
      return refused(409, 'proposal_stale')()
    })

    click('Approve: Add an internal note')

    expect((await panel.findByRole('alert')).textContent).toMatch(/could not be updated: reload it/)
  })

  it('checks the proposals again when the ticket changes', async () => {
    const { api, stored } = await open(run([note]), run([{ ...note, status: 'Stale' }]))
    await screen.findByRole('option', { name: 'Network' })

    click('Save classification')

    expect(await screen.findByText(/Out of date: the ticket changed/)).toBeDefined()
    expect(screen.queryByRole('button', { name: /^Approve/ })).toBeNull()
    expect(stored.version).toBe(3)
    expect(api.writes()).toHaveLength(1)
  })

  it.each([
    [{ readStaffDocuments: true }, /read documents that only staff may see\./],
    [{ readOtherTickets: true }, /read tickets of other people\./],
    [{ readStaffDocuments: true, readOtherTickets: true }, /only staff may see and tickets of other/],
  ])('warns next to a comment for the requester: %o', async (flags, message) => {
    const { panel } = await open(run(all, flags))
    const item = panel.getByText('It is fixed.').closest('li')!
    expect(item.textContent).toMatch(message)
    expect(panel.getAllByText(/repeats nothing from them/)).toHaveLength(1)
  })

  it('says when a limit stopped the agent', async () => {
    const { panel } = await open(run([note], { summary: null, stopped: 'time' }))
    expect(panel.getByText(/stopped before it finished: it ran out of time/)).toBeDefined()
    expect(panel.queryByText('In the agent’s words')).toBeNull()
  })

  it('says when there is nothing to decide', async () => {
    const { panel } = await open(run([]))
    expect(panel.getByText('The agent proposed nothing.')).toBeDefined()
  })

  it('shows why a run failed, with what it did until then', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    api.switchAccount(other)
    api.setTicketRuns({ id: 'run-1', kind: 'Triage', status: 'Failed' })
    api.setAnswers({ ...run([], {}, 'Failed'), error: 'The agent reached one of its limits.' })
    renderAt('/tickets/ticket-1')
    const panel = within(await screen.findByRole('region', { name: 'AI agent' }))

    expect(await panel.findByText('The agent reached one of its limits.')).toBeDefined()
    expect(panel.getByText('fake-chat chose: search_tickets.').closest('li')!.textContent).toMatch(/^Model/)
    expect(panel.getByText(/^Searched the tickets/).closest('li')!.textContent).toMatch(/^Code/)
    expect(panel.getByText(/Model calls: 3 \(1 failed\)\. Tokens read: 4,200, written: 150\. Cost: <\$0\.0001\./)).toBeDefined()
  })
})

describe('AI runs', () => {
  it('lists the runs of every ticket, and opens one', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    api.switchAccount(other)
    api.setTicketRuns(
      { id: 'run-1', kind: 'Triage', status: 'Succeeded' },
      { id: 'run-2', kind: 'Answer', status: 'Failed', ticketId: null, ticketNumber: null, question: 'Which port?' },
    )
    api.setAnswers(run([{ ...note, status: 'Rejected' }]))
    renderAt('/ai-runs')

    const entry = (await screen.findByText('Agent')).closest('details')!
    expect(screen.getByRole('link', { name: 'Ticket #1' }).getAttribute('href')).toBe('/tickets/ticket-1')
    expect(screen.getByText('Which port?')).toBeDefined()
    expect(api.calls.some((call) => call.url === '/api/ai/runs/run-1')).toBe(false)

    entry.open = true

    expect(await screen.findByText('Add an internal note: rejected')).toBeDefined()
    expect(screen.getByText('fake-chat chose: search_tickets.')).toBeDefined()
  })

  it('says when there are none, and when they cannot be read', async () => {
    const api = fakeApi({ signedIn: true })
    api.switchAccount(other)
    api.setDataAvailable(false)
    renderAt('/ai-runs')
    expect(await screen.findByText('The runs could not be loaded.')).toBeDefined()

    api.setDataAvailable(true)
    expect(screen.getByText('The numbers could not be loaded.')).toBeDefined()
    screen.getAllByRole('button', { name: /again|retry/i }).forEach((retry) => retry.click())
    expect(await screen.findByText('The AI has not been used yet.')).toBeDefined()
    expect(await screen.findByText(/^No AI runs in the last 30 days/)).toBeDefined()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows the numbers of the last 30 days, and says which runs were simulated', async () => {
    const api = fakeApi({ signedIn: true })
    api.switchAccount(other)
    api.setMetrics({
      kinds: [
        { kind: 'Analyze', unfinished: 0, succeeded: 0, failed: 1, p50Ms: null, p95Ms: null },
        { kind: 'Answer', unfinished: 1, succeeded: 3, failed: 0, p50Ms: 1240, p95Ms: 24000 },
      ],
      abstained: 1,
      proposals: { pending: 1, executed: 4, rejected: 2, stale: 3, expired: 5 },
      models: [
        { provider: 'ollama', model: 'qwen3:1.7b', calls: 9, failedCalls: 2, inputTokens: 41200, outputTokens: 900, cost: 0 },
        { provider: 'openai', model: 'small-embedder', calls: 1, failedCalls: 0, inputTokens: 5, outputTokens: 0, cost: 0.0000001 },
      ],
      simulatedRuns: 2,
    })
    renderAt('/ai-runs')

    const rowOf = async (name: string) =>
      [...(await screen.findByRole('row', { name: new RegExp(`^${name}`) })).children].map(
        (cell) => cell.textContent,
      )
    expect(await rowOf('Analysis')).toEqual(['Analysis', '0', '1', '0', '–', '–'])
    expect(await rowOf('Question')).toEqual(['Question', '3', '0', '1', '1.2 s', '24.0 s'])
    expect(await rowOf('qwen3')).toEqual(['qwen3:1.7b (ollama)', '9', '2', '41,200', '900', '$0.0000'])
    expect((await rowOf('small-embedder')).at(-1)).toBe('<$0.0001')
    expect(screen.getByText('1 of 3 (33%)')).toBeDefined()
    const count = (label: string) => screen.getByText(label).nextElementSibling!.textContent
    expect(['Approved', 'Rejected', 'Waiting', 'Out of date', 'Expired'].map(count)).toEqual(['4', '2', '1', '3', '5'])
    expect(screen.getByText(/^Includes 2 simulated runs/)).toBeDefined()
  })
})
