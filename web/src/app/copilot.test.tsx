import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user } from './fakeApi'

const ticket = { title: 'VPN drops', description: 'Every ten minutes.', priority: 'High' }
const source = {
  chunkId: 'chunk-1',
  documentId: 'document-1',
  title: 'VPN guide',
  heading: 'VPN > Drops',
  page: null,
  text: 'Use a wired network.',
}
const analysis = {
  summary: 'The VPN disconnects at home.',
  intent: 'A stable VPN.',
  category: 'Network',
  priority: 'Medium',
  missingInformation: ['The client version.'],
  escalation: { needed: false, reason: null },
  resolutionSteps: [
    { text: 'Try a wired network.', citations: ['chunk-1'] },
    { text: 'Restart the laptop.', citations: [] },
  ],
  draftReply: 'Which client version do you use?',
  readStaffDocuments: false,
  sources: [source],
}
const run = (status: string, rest = {}) => ({
  id: 'run-1',
  kind: 'Analyze',
  status,
  requestedByName: 'Bea',
  createdAt: '2026-03-01T13:00:00Z',
  error: null,
  result: null,
  steps: [],
  ...rest,
})
const analyzed = (rest = {}) =>
  run('Succeeded', {
    result: { ...analysis, ...rest },
    steps: [{ ordinal: 1, kind: 'Deterministic', summary: 'Read ticket #1.' }],
  })

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/** Bea, the ticket's agent, looking at Ana's ticket. */
async function open(prepare: (api: ReturnType<typeof fakeApi>) => void = () => {}) {
  const api = fakeApi({ signedIn: true })
  const stored = api.addTicket(user, ticket)
  api.assignAsSomeoneElse(stored, other)
  api.switchAccount(other)
  prepare(api)
  renderAt('/tickets/ticket-1')
  const panel = await screen.findByRole('region', { name: 'AI Copilot' })
  return { api, stored, panel: within(panel) }
}

/** With an analysis already made. */
async function openAnalyzed(rest = {}) {
  const opened = await open((api) => {
    api.setTicketRuns({ id: 'run-9', kind: 'Analyze', status: 'Succeeded' })
    api.setAnswers(analyzed(rest))
  })
  await opened.panel.findByText(analysis.summary)
  return opened
}

const comment = () => screen.getByLabelText('New comment') as HTMLTextAreaElement
const select = (label: string) => screen.getByLabelText(label) as HTMLSelectElement

describe('AI Copilot', () => {
  it('analyzes a ticket and shows every part of the result', async () => {
    const { api, panel } = await open((api) =>
      api.setAnswers(run('Queued'), run('Running'), analyzed({ escalation: { needed: true, reason: 'Many people.' } })),
    )
    await waitFor(() =>
      expect((panel.getByRole('button', { name: 'Analyze ticket' }) as HTMLButtonElement).disabled).toBe(false),
    )

    click('Analyze ticket')

    expect(await panel.findByText('Waiting for the analysis to start.')).toBeDefined()
    expect((panel.getByRole('button', { name: 'Analyzing…' }) as HTMLButtonElement).disabled).toBe(true)
    expect(await panel.findByText(/This can take a minute/, {}, { timeout: 3000 })).toBeDefined()
    expect(await panel.findByText(analysis.summary, {}, { timeout: 3000 })).toBeDefined()
    for (const text of [
      analysis.intent, 'Many people.', 'Network, Medium priority', 'The client version.',
      analysis.draftReply, source.text, 'Read ticket #1.',
    ]) {
      expect(panel.getByText(text)).toBeDefined()
    }
    expect(panel.getByText('Try a wired network.').textContent).toContain('[1]')
    expect(panel.getByText('Restart the laptop.').textContent).toContain('(no source)')
    expect(api.writes()).toMatchObject([{ url: '/api/tickets/ticket-1/ai/runs', body: { kind: 'Analyze' } }])
  })

  it('is not there for requesters', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    renderAt('/tickets/ticket-1')

    await screen.findByLabelText('New comment')

    expect(screen.queryByRole('region', { name: 'AI Copilot' })).toBeNull()
    expect(api.calls.some((call) => call.url.includes('/ai/'))).toBe(false)
  })

  it('fills the classification in, and only the person saves it', async () => {
    const { api } = await openAnalyzed()
    await screen.findByRole('option', { name: 'Network' })

    click('Fill in the classification')

    await waitFor(() => expect(select('Category').value).toBe('3'))
    expect(select('Priority').value).toBe('Medium')
    await waitFor(() => expect(document.activeElement).toBe(select('Category')))
    expect(api.writes()).toEqual([])

    click('Save classification')

    expect(await screen.findByText('Medium priority')).toBeDefined()
    expect(api.writes()[0].body).toEqual({ categoryId: 3, priority: 'Medium', version: 2 })
    expect(screen.queryByText(/Filled in from the analysis/)).toBeNull()
    expect(screen.getByText('The ticket already has it.')).toBeDefined()
  })

  it('says when the suggested category is gone, and keeps the current one', async () => {
    await openAnalyzed({ category: 'Retired' })
    await screen.findByRole('option', { name: 'Network' })

    click('Fill in the classification')

    expect(await screen.findByText(/There is no category "Retired" now/)).toBeDefined()
    expect(select('Category').value).toBe('2')
  })

  it('puts the draft in the comment form without posting it or losing what was there', async () => {
    const { api } = await openAnalyzed()
    type('New comment', 'Hello Ana.')

    click('Edit as a comment')
    click('Edit as a comment')

    expect(comment().value).toBe(`Hello Ana.\n\n${analysis.draftReply}`)
    expect(document.activeElement).toBe(comment())
    expect(api.writes()).toEqual([])

    type('New comment', 'Which version?')
    click('Post comment')
    expect(await screen.findByText('Comment posted.')).toBeDefined()
    expect(comment().value).toBe('')
  })

  it.each([
    [{ readStaffDocuments: true }, /read documents that only staff may see\. Check that the draft/],
    [{ readOtherTickets: true }, /read tickets of other people\. Check that the draft/],
  ])('warns about a draft written after reading what a requester may not', async (read, text) => {
    const { panel } = await openAnalyzed(read)
    expect(panel.getByText(text)).toBeDefined()
  })

  it('explains a draft that was left out', async () => {
    const { panel } = await openAnalyzed({ draftReply: null })
    expect(panel.getByText(/Left out: the model kept asking/)).toBeDefined()
    expect(panel.queryByRole('button', { name: 'Edit as a comment' })).toBeNull()
  })

  it('shows an analysis from before, which only has a summary', async () => {
    const { panel } = await open((api) => {
      api.setTicketRuns({ id: 'run-9', kind: 'Analyze', status: 'Succeeded' })
      api.setAnswers(run('Succeeded', { result: { summary: 'An old one.' } }))
    })

    expect(await panel.findByText('An old one.')).toBeDefined()
    expect(panel.queryByText('Draft reply')).toBeNull()
    expect(panel.queryByText('Classification')).toBeNull()
  })

  it('says when the ticket changed after the analysis', async () => {
    const { panel } = await open((api) => {
      api.setTicketRuns({ id: 'run-9', kind: 'Analyze', status: 'Succeeded' })
      api.setAnswers({ ...analyzed(), createdAt: '2026-03-01T11:00:00Z' })
    })
    expect(await panel.findByText('The ticket has changed since this analysis.')).toBeDefined()
  })

  it('offers no action that the person cannot do', async () => {
    const { stored, api, panel } = await openAnalyzed()
    api.move(stored, other, 'Closed')
    cleanup()
    renderAt('/tickets/ticket-1')
    const again = within(await screen.findByRole('region', { name: 'AI Copilot' }))

    expect(await again.findByText(analysis.summary)).toBeDefined()
    expect(again.queryByRole('button', { name: 'Edit as a comment' })).toBeNull()
    expect(panel).toBeDefined()
  })

  it('shows why a run failed, and can start another one', async () => {
    const { panel } = await open((api) => {
      api.setTicketRuns({ id: 'run-9', kind: 'Analyze', status: 'Failed' })
      api.setAnswers(run('Failed', { error: 'The AI service took too long.' }))
    })
    expect(await panel.findByText('The AI service took too long.')).toBeDefined()
    expect((panel.getByRole('button', { name: 'Analyze again' }) as HTMLButtonElement).disabled).toBe(false)
  })

  it.each([
    [429, undefined, /Wait a minute/],
    [503, 'ai_not_configured', /not configured/],
    [500, undefined, /could not be started/],
  ])('explains a refused start: %s', async (status, code, message) => {
    const { panel } = await open((api) => api.refuseQuestions(status, code))
    await waitFor(() =>
      expect((panel.getByRole('button', { name: 'Analyze ticket' }) as HTMLButtonElement).disabled).toBe(false),
    )
    click('Analyze ticket')
    expect((await panel.findByRole('alert')).textContent).toMatch(message)
  })

  it('reads the result again after an error, without starting another run', async () => {
    const { api, panel } = await open((api) => api.setAnswers(analyzed()))
    await waitFor(() =>
      expect((panel.getByRole('button', { name: 'Analyze ticket' }) as HTMLButtonElement).disabled).toBe(false),
    )
    api.setDataAvailable(false)
    click('Analyze ticket')
    expect(await panel.findByText('The analysis could not be loaded.')).toBeDefined()
    api.setDataAvailable(true)
    click('Load it again')
    expect(await panel.findByText(analysis.summary)).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })
})
