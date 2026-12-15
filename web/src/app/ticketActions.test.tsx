import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user, type Account } from './fakeApi'

const cory: Account = { id: '3', email: 'cory@example.test', displayName: 'Cory', role: 'SupportAgent' }
const ticket = { title: 'Printer on fire', description: 'Smoke everywhere.', priority: 'High' }

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/** Bea, an agent, looking at Ana's ticket. */
async function openAsAgent() {
  const api = fakeApi({ signedIn: true, staff: [cory] })
  const stored = api.addTicket(user, ticket)
  api.switchAccount(other)
  renderAt('/tickets/ticket-1')
  await screen.findByRole('button', { name: 'Take ticket' })
  return { api, stored }
}

describe('assignment and classification', () => {
  it('takes a ticket, hands it over and shows each change in the history', async () => {
    const { api } = await openAsAgent()

    click('Take ticket')

    expect(await screen.findByText('Bea assigned the ticket to Bea', { exact: false })).toBeDefined()
    expect(screen.queryByRole('button', { name: 'Take ticket' })).toBeNull()
    await waitFor(() => expect(document.activeElement?.textContent).toBe('Ticket updated.'))
    expect(api.writes()[0].body).toEqual({ assigneeId: other.id, version: 1 })

    await screen.findByRole('option', { name: 'Cory' })
    type('Assign to', cory.id)
    click('Assign')

    expect(await screen.findByText('reassigned the ticket from Bea to Cory', { exact: false })).toBeDefined()
    // Cory's ticket is no longer Bea's to manage.
    expect(screen.queryByRole('button', { name: 'Assign' })).toBeNull()
  })

  it('classifies a ticket', async () => {
    const { api } = await openAsAgent()
    await screen.findByRole('option', { name: 'Network' })

    type('Category', '3')
    type('Priority', 'Urgent')
    click('Save classification')

    expect(await screen.findByText('Urgent priority')).toBeDefined()
    expect(api.writes()[0].body).toEqual({ categoryId: 3, priority: 'Urgent', version: 1 })
  })

  it('reloads and explains when someone else changed the ticket first', async () => {
    const { api, stored } = await openAsAgent()
    api.assignAsSomeoneElse(stored, cory)

    click('Take ticket')

    expect((await screen.findByRole('alert')).textContent).toContain('Someone else changed this ticket')
    expect(screen.getByText('Cory assigned the ticket to Cory', { exact: false })).toBeDefined()
    expect(screen.queryByRole('button', { name: 'Take ticket' })).toBeNull()
    expect(api.writes()).toHaveLength(1)
  })

  it('offers no actions to the requester', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)

    renderAt('/tickets/ticket-1')

    await screen.findByText('Created by Ana', { exact: false })
    expect(screen.queryByRole('heading', { name: 'Actions' })).toBeNull()
  })
})

describe('status changes', () => {
  const comment = () => screen.getByLabelText<HTMLTextAreaElement>('Resolution comment')

  it('lets an agent take a ticket, work on it and resolve it', async () => {
    const { api } = await openAsAgent()
    click('Take ticket')
    fireEvent.click(await screen.findByRole('button', { name: 'Start progress' }))

    fireEvent.click(await screen.findByRole('button', { name: 'Resolve' }))
    click('Confirm: resolve')
    expect(screen.getByText('Write a comment first.')).toBeDefined()
    expect(api.writes()).toHaveLength(2)

    type('Resolution comment', '  Replaced the fuse. ')
    click('Confirm: resolve')

    expect(await screen.findByText('Replaced the fuse.')).toBeDefined()
    expect(screen.queryByLabelText('Resolution comment')).toBeNull()
    expect(api.writes()[2]).toMatchObject({
      method: 'POST',
      body: { status: 'Resolved', comment: 'Replaced the fuse.', version: 3 },
    })
  })

  it('lets the requester read the history and reopen with a reason', async () => {
    const api = fakeApi({ signedIn: true })
    const stored = api.addTicket(user, ticket)
    api.assignAsSomeoneElse(stored, cory)
    api.move(stored, cory, 'Resolved', 'Replaced the fuse.')
    renderAt('/tickets/ticket-1')
    expect(await screen.findByText('Replaced the fuse.')).toBeDefined()
    expect(screen.queryByRole('button', { name: 'Take ticket' })).toBeNull()

    click('Reopen')
    type('Reason for reopening', 'Smoking again.')
    click('Confirm: reopen')

    expect(await screen.findByText('Smoking again.')).toBeDefined()
    expect(screen.queryByRole('button', { name: 'Reopen' })).toBeNull()
  })

  async function draftResolution() {
    const context = await openAsAgent()
    click('Take ticket')
    fireEvent.click(await screen.findByRole('button', { name: 'Start progress' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Resolve' }))
    type('Resolution comment', 'Long explanation')
    return context
  }

  it('keeps the comment after a conflict and waits for the user', async () => {
    const { api, stored } = await draftResolution()
    api.move(stored, cory, 'WaitingForRequester')

    click('Confirm: resolve')

    expect((await screen.findByRole('alert')).textContent).toContain('Someone else changed this ticket')
    expect(comment().value).toBe('Long explanation')
    expect(api.writes()).toHaveLength(3)

    click('Confirm: resolve')
    expect(await screen.findByText('Long explanation', { selector: 'blockquote' })).toBeDefined()
    expect(api.writes()).toHaveLength(4)
  })

  it('keeps the text even when the action is gone after the conflict', async () => {
    const { api, stored } = await draftResolution()
    api.assignAsSomeoneElse(stored, cory)

    click('Confirm: resolve')

    expect(await screen.findByText('This action is no longer available', { exact: false })).toBeDefined()
    expect(comment().value).toBe('Long explanation')
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Confirm: resolve' }).disabled).toBe(true)
  })

  it('discards the comment when another account took over', async () => {
    const { api } = await draftResolution()
    api.switchAccount(cory)

    click('Confirm: resolve')

    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Account: ?Cory/ })).toBeDefined(),
    )
    expect(screen.queryByDisplayValue('Long explanation')).toBeNull()
    expect(api.writes()).toHaveLength(3)
  })
})
