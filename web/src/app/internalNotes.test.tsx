import { cleanup, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user } from './fakeApi'

const ticket = { title: 'Printer on fire', description: 'Smoke everywhere.', priority: 'High' }
const note = { id: 'note-1', authorName: 'Cory', body: 'Same as last week.', createdAt: '2026-03-01T12:15:00Z' }

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function open(asStaff = true) {
  const api = fakeApi({ signedIn: true })
  const stored = api.addTicket(user, ticket)
  stored.notes.push(note)
  if (asStaff) api.switchAccount(other)
  renderAt('/tickets/ticket-1')
  await screen.findByRole('heading', { name: 'Timeline' })
  return { api, stored }
}

const field = () => screen.getByLabelText('New internal note') as HTMLTextAreaElement

describe('internal notes', () => {
  it('shows them to support staff, marked, and adds one without touching the ticket', async () => {
    const { api, stored } = await open()

    const item = (await screen.findByText(note.body)).closest('li')!
    expect(item.textContent).toContain('Internal')
    expect(item.textContent).toContain('Cory')

    type('New internal note', '  The vendor knows.  ')
    click('Save internal note')

    expect(await screen.findByText('Note saved.')).toBeDefined()
    expect((await screen.findByText('The vendor knows.')).closest('li')!.textContent).toContain('Internal')
    expect(field().value).toBe('')
    expect(api.writes()).toMatchObject([
      { url: '/api/tickets/ticket-1/internal-notes', body: { body: 'The vendor knows.' } },
    ])
    expect(stored.version).toBe(1)
  })

  it('is not there for requesters, who do not even ask for them', async () => {
    const { api } = await open(false)
    await screen.findByLabelText('New comment')

    expect(screen.queryByLabelText('New internal note')).toBeNull()
    expect(screen.queryByText(note.body)).toBeNull()
    expect(api.calls.some((call) => call.url.includes('internal-notes'))).toBe(false)
  })

  it('checks the note before sending it', async () => {
    const { api } = await open()
    await screen.findByText(note.body)

    click('Save internal note')
    expect(await screen.findByText('Write a note first.')).toBeDefined()
    type('New internal note', 'x'.repeat(4001))
    click('Save internal note')

    expect(await screen.findByText(/Use at most 4000 characters/)).toBeDefined()
    expect(api.writes()).toEqual([])
  })

  it('keeps the text when the note is refused', async () => {
    const { api } = await open()
    await screen.findByText(note.body)
    api.refuseQuestions(500)

    type('New internal note', 'Keep me.')
    click('Save internal note')

    expect((await screen.findByRole('alert')).textContent).toMatch(/could not be confirmed/)
    expect(field().value).toBe('Keep me.')
    await waitFor(() => expect(field().readOnly).toBe(false))
  })
})
