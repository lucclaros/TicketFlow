import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, user, type Account } from './fakeApi'

const cory: Account = { id: '3', email: 'cory@example.test', displayName: 'Cory', role: 'SupportAgent' }
const ticket = { title: 'Printer on fire', description: 'Smoke everywhere.', priority: 'High' }

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const draft = () => screen.getByLabelText<HTMLTextAreaElement>('New comment')
const posts = (api: ReturnType<typeof fakeApi>) =>
  api.writes().filter((call) => call.url.endsWith('/comments'))
const quotes = (text: string) => screen.queryAllByText(text, { selector: 'blockquote' })

/** Delays the requests whose address ends this way until the returned function is called. */
function holdRequests(ending: string) {
  let release = () => {}
  const held = new Promise<void>((resolve) => (release = resolve))
  const answer = window.fetch
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    if (url.endsWith(ending)) await held
    return answer(url, init)
  })
  return release
}

/** Ana, the requester, looking at her ticket, which Bea works on. */
async function openAsRequester() {
  const api = fakeApi({ signedIn: true, staff: [cory] })
  const stored = api.addTicket(user, ticket)
  api.assignAsSomeoneElse(stored, other)
  renderAt('/tickets/ticket-1')
  await screen.findByLabelText('New comment')
  return { api, stored }
}

describe('conversation', () => {
  it('shows loading, then an empty conversation, then what is posted', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    const release = holdRequests('/comments')
    renderAt('/tickets/ticket-1')
    expect(await screen.findByText('Loading the conversation…')).toBeDefined()
    release()
    expect(await screen.findByText('No comments yet.')).toBeDefined()

    click('Post comment')
    expect(screen.getByText('Write a comment first.')).toBeDefined()
    expect(posts(api)).toHaveLength(0)

    type('New comment', '  It is still smoking. ')
    click('Post comment')
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Working…' }).disabled).toBe(true)

    expect(await screen.findByText('It is still smoking.', { selector: 'blockquote' })).toBeDefined()
    expect(screen.getByText('Ana (Requester)')).toBeDefined()
    expect(screen.getByText('Comment posted.')).toBeDefined()
    expect(draft().value).toBe('')
    expect(posts(api)).toHaveLength(1)
    expect(posts(api)[0].body).toEqual({ body: 'It is still smoking.', version: 1 })
  })

  it('lists a comment written with a status change only once, in order', async () => {
    const api = fakeApi({ signedIn: true })
    const stored = api.addTicket(user, ticket)
    api.assignAsSomeoneElse(stored, other)
    api.say(stored, user, 'First question')
    api.move(stored, other, 'Resolved', 'Replaced the fuse.')
    api.say(stored, user, 'Thanks')

    renderAt('/tickets/ticket-1')
    await screen.findByText('Thanks', { selector: 'blockquote' })

    expect(quotes('Replaced the fuse.')).toHaveLength(1)
    const text = screen.getByRole('region', { name: 'Timeline' }).textContent!
    const order = ['Created by Ana', 'assigned the ticket', 'Replaced the fuse.']
    expect(order.map((part) => text.indexOf(part))).toEqual(
      order.map((part) => text.indexOf(part)).toSorted((a, b) => a - b),
    )
    expect(screen.getByText('Bea (Support)')).toBeDefined()
  })

  it('returns a waiting ticket to in progress when the requester answers', async () => {
    const api = fakeApi({ signedIn: true })
    const stored = api.addTicket(user, ticket)
    api.assignAsSomeoneElse(stored, other)
    api.move(stored, other, 'WaitingForRequester')
    renderAt('/tickets/ticket-1')
    await screen.findByLabelText('New comment')

    type('New comment', 'The blue one.')
    click('Post comment')

    expect(
      await screen.findByText('Ana changed the status from Waiting for requester to In progress', {
        exact: false,
      }),
    ).toBeDefined()
    await screen.findByText('Comment posted.')
    expect(quotes('The blue one.')).toHaveLength(1)
  })

  it('keeps the draft after a conflict, reloads, and waits for the user', async () => {
    const { api, stored } = await openAsRequester()
    type('New comment', 'My answer')
    api.say(stored, other, 'Posted meanwhile')

    click('Post comment')

    expect((await screen.findByRole('alert')).textContent).toContain('Someone else changed this ticket')
    expect(await screen.findByText('Posted meanwhile', { selector: 'blockquote' })).toBeDefined()
    await screen.findByRole('button', { name: 'Post comment' })
    expect(draft().value).toBe('My answer')
    expect(posts(api)).toHaveLength(1)
    expect(quotes('My answer')).toHaveLength(0)

    click('Post comment')
    await screen.findByText('Comment posted.')
    await waitFor(() => expect(quotes('My answer')).toHaveLength(1))
    expect(posts(api)).toHaveLength(2)
  })

  it('locks the field while a comment is being sent, and sends it once', async () => {
    const { api } = await openAsRequester()
    type('New comment', 'Sent once')
    const release = holdRequests('/comments')
    const form = draft().form!

    // Twice before the screen updates, and once more after it has.
    act(() => {
      form.requestSubmit()
      form.requestSubmit()
    })
    fireEvent.submit(form)

    expect(draft().readOnly).toBe(true)
    expect(draft().value).toBe('Sent once')

    release()
    await screen.findByText('Comment posted.')
    expect(draft().readOnly).toBe(false)
    expect(draft().value).toBe('')
    expect(posts(api)).toHaveLength(1)
  })

  it('unlocks the field and keeps the text when a delayed send fails', async () => {
    const { api, stored } = await openAsRequester()
    type('New comment', 'My answer')
    api.say(stored, other, 'Posted meanwhile')
    const release = holdRequests('/comments')

    click('Post comment')
    expect(draft().readOnly).toBe(true)

    release()
    await screen.findByRole('alert')
    expect(draft().readOnly).toBe(false)
    expect(draft().value).toBe('My answer')
    type('New comment', 'My edited answer')
    expect(draft().value).toBe('My edited answer')
    expect(posts(api)).toHaveLength(1)
  })

  it('does not allow sending again until a failed reload succeeds', async () => {
    const { api, stored } = await openAsRequester()
    type('New comment', 'My answer')
    api.say(stored, other, 'Posted meanwhile')
    api.setDataAvailable(false)

    click('Post comment')

    expect(
      await screen.findByText('Reload it before sending again.', { exact: false }),
    ).toBeDefined()
    expect(draft().value).toBe('My answer')
    const send = () => screen.getByRole<HTMLButtonElement>('button', { name: 'Post comment' })
    expect(send().disabled).toBe(true)

    api.setDataAvailable(true)
    click('Reload ticket')
    await waitFor(() => expect(send().disabled).toBe(false))
    expect(screen.queryByRole('button', { name: 'Reload ticket' })).toBeNull()
    expect(posts(api)).toHaveLength(1)
  })

  it('keeps the text of a ticket that was closed while writing', async () => {
    const { api, stored } = await openAsRequester()
    type('New comment', 'Too late')
    api.move(stored, other, 'Closed')

    click('Post comment')

    expect(await screen.findByText('You cannot comment on this ticket now', { exact: false })).toBeDefined()
    expect(draft().value).toBe('Too late')
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Post comment' }).disabled).toBe(true)
    expect(posts(api)).toHaveLength(1)
  })

  it('shows a closed conversation as read-only', async () => {
    const api = fakeApi({ signedIn: true })
    const stored = api.addTicket(user, ticket)
    api.say(stored, user, 'Old comment')
    api.move(stored, other, 'Closed')

    renderAt('/tickets/ticket-1')

    expect(await screen.findByText('The conversation is read-only.', { exact: false })).toBeDefined()
    expect(screen.getByText('Old comment', { selector: 'blockquote' })).toBeDefined()
    expect(screen.queryByLabelText('New comment')).toBeNull()
  })

  it('becomes read-only when the ticket is closed after commenting', async () => {
    const api = fakeApi({ signedIn: true })
    const stored = api.addTicket(user, ticket)
    api.move(stored, other, 'Resolved', 'Replaced the fuse.')
    renderAt('/tickets/ticket-1')
    await screen.findByLabelText('New comment')
    type('New comment', 'It works now.')
    click('Post comment')
    await screen.findByText('Comment posted.')

    click('Close ticket')
    click('Confirm: close ticket')

    expect(await screen.findByText('The conversation is read-only.', { exact: false })).toBeDefined()
    expect(screen.queryByLabelText('New comment')).toBeNull()
    expect(screen.queryByText('You cannot comment on this ticket now', { exact: false })).toBeNull()
  })

  it('offers a retry when the conversation cannot be loaded', async () => {
    const api = fakeApi({ signedIn: true })
    api.addTicket(user, ticket)
    renderAt('/tickets/ticket-1')
    await screen.findByText('No comments yet.')

    api.setDataAvailable(false)
    type('New comment', 'Hello')
    click('Post comment')
    fireEvent.click((await screen.findAllByRole('button', { name: 'Try again' }))[0])

    api.setDataAvailable(true)
    for (const button of screen.getAllByRole('button', { name: 'Try again' })) fireEvent.click(button)
    expect(await screen.findByText('Hello', { selector: 'blockquote' })).toBeDefined()
    expect(posts(api)).toHaveLength(1)
  })

  it('discards the draft and the conversation when another account takes over', async () => {
    const { api } = await openAsRequester()
    type('New comment', 'Private text of Ana')
    api.switchAccount(cory)

    click('Post comment')

    await screen.findByRole('button', { name: /Account: ?Cory/ })
    expect(screen.queryByDisplayValue('Private text of Ana')).toBeNull()
    expect(posts(api)).toHaveLength(1)
  })
})
