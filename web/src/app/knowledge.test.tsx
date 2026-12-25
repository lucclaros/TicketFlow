import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type } from './fakeApi'

const question = 'When does the reset link expire?'
const run = (status: string, rest = {}) => ({
  id: 'run-1',
  status,
  question,
  error: null,
  result: null,
  ...rest,
})
const source = {
  chunkId: 'chunk-1',
  documentId: 'document-1',
  title: 'Password reset',
  heading: 'Reset > Link',
  page: null,
  text: 'The link expires after one hour.',
}
const result = { answerable: true, reason: null, answer: 'After one hour.', sources: [source] }
const answered = run('Succeeded', { result })

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function signedInAsStaff() {
  const api = fakeApi({ signedIn: true })
  api.switchAccount(other)
  return api
}

async function ask(text = question) {
  await screen.findByRole('heading', { name: 'Ask the knowledge base' })
  type('Question', text)
  click('Ask')
}

describe('ask the knowledge base', () => {
  it('waits for the run, then shows the answer with its sources', async () => {
    const api = signedInAsStaff()
    api.setAnswers(run('Queued'), answered)
    renderAt('/knowledge')

    await ask(`  ${question} `)

    expect(await screen.findByText(/Looking for an answer/)).toBeDefined()
    expect((screen.getByRole('button', { name: 'Working…' }) as HTMLButtonElement).disabled).toBe(true)
    const answer = await screen.findByRole('region', { name: 'Answer' }, { timeout: 3000 })
    expect(within(answer).getByText('After one hour.')).toBeDefined()
    expect(within(answer).getByText(question)).toBeDefined()
    const [item] = within(answer).getAllByRole('listitem')
    expect(item.textContent).toContain('Password reset · Reset > Link')
    expect(item.textContent).toContain(source.text)
    expect(api.writes().map((call) => call.body)).toEqual([{ question }])
    expect(screen.queryByText(/Looking for an answer/)).toBeNull()
  })

  it('names the page of a PDF', async () => {
    const api = signedInAsStaff()
    api.setAnswers(
      run('Succeeded', {
        result: { ...result, sources: [{ ...source, heading: null, page: 4 }] },
      }),
    )
    renderAt('/knowledge')

    await ask()

    expect((await screen.findByRole('region', { name: 'Answer' })).textContent).toContain('page 4')
  })

  it.each([
    ['no_sources', /nothing close enough/],
    ['not_in_sources', /do not answer this question/],
    ['invalid_answer', /so none is shown/],
  ])('says why there is no answer: %s', async (reason, message) => {
    const api = signedInAsStaff()
    api.setAnswers(
      run('Succeeded', { result: { answerable: false, reason, answer: null, sources: [] } }),
    )
    renderAt('/knowledge')

    await ask()

    const region = await screen.findByRole('region', { name: 'No answer' })
    expect(within(region).getByText(message)).toBeDefined()
    expect(within(region).queryByText('Sources')).toBeNull()
  })

  it('shows why a run failed', async () => {
    const api = signedInAsStaff()
    api.setAnswers(run('Failed', { error: 'The model could not be reached.' }))
    renderAt('/knowledge')

    await ask()

    expect(await screen.findByText('The model could not be reached.')).toBeDefined()
    expect((screen.getByRole('button', { name: 'Ask' }) as HTMLButtonElement).disabled).toBe(false)
  })

  it('reads the answer again after an error, without asking twice', async () => {
    const api = signedInAsStaff()
    api.setAnswers(answered)
    renderAt('/knowledge')
    await screen.findByRole('heading', { name: 'Ask the knowledge base' })
    api.setDataAvailable(false)

    await ask()
    expect(await screen.findByText('The answer could not be loaded.')).toBeDefined()
    api.setDataAvailable(true)
    click('Try again')

    expect(await screen.findByText('After one hour.')).toBeDefined()
    expect(api.writes()).toHaveLength(1)
  })

  it.each([
    [429, undefined, /Wait a minute/],
    [503, 'ai_not_configured', /not configured/],
    [500, undefined, /could not be sent/],
  ])('explains a refused question: %s', async (status, code, message) => {
    const api = signedInAsStaff()
    api.refuseQuestions(status, code)
    renderAt('/knowledge')

    await ask()

    expect((await screen.findByRole('alert')).textContent).toMatch(message)
    expect((screen.getByLabelText('Question') as HTMLTextAreaElement).value).toBe(question)
  })

  it('checks the question before sending it', async () => {
    const api = signedInAsStaff()
    renderAt('/knowledge')

    await ask('  ')
    expect(await screen.findByText('Write a question first.')).toBeDefined()
    await ask('x'.repeat(501))
    expect(await screen.findByText(/There are 501/)).toBeDefined()
    expect(api.writes()).toHaveLength(0)
  })

  it('is only for support staff', async () => {
    fakeApi({ signedIn: true })
    renderAt('/knowledge')

    expect(await screen.findByRole('heading', { name: 'Dashboard' })).toBeDefined()
    expect(screen.queryByRole('link', { name: 'Knowledge base' })).toBeNull()
    await waitFor(() => expect(screen.queryByLabelText('Question')).toBeNull())
  })
})
