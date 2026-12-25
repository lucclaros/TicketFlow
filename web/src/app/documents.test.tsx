import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { click, fakeApi, other, renderAt, type, type Account } from './fakeApi'

const admin: Account = { id: '3', email: 'ada@example.test', displayName: 'Ada', role: 'Administrator' }
const at = '2026-03-01T13:00:00Z'
const job = (status = 'Succeeded', rest = {}) => ({
  id: `job-${status}`,
  kind: 'Ingest',
  status,
  attempts: 1,
  error: null,
  createdAt: at,
  finishedAt: status === 'Queued' ? null : at,
  ...rest,
})
const vpn = {
  id: 'doc-1',
  title: 'VPN guide',
  audience: 'Everyone',
  fileName: 'vpn.md',
  sizeBytes: 2048,
  status: 'Ready',
  error: null as string | null,
  createdAt: at,
  chunkCount: 2,
  latestJob: job(),
  sourceTicket: null as { id: string; number: number } | null,
}
const pending = { ...vpn, id: 'doc-2', title: 'Printers', audience: 'Staff', status: 'Pending', chunkCount: 0, latestJob: job('Queued') }
const page = (...items: object[]) => ({ status: 200, body: { items, page: 1, pageSize: 20, totalCount: items.length } })
const chunks = [
  { ordinal: 0, heading: 'VPN > Connect', page: null, text: 'Open <b>the</b> client.' },
  { ordinal: 1, heading: null, page: 3, text: 'Renew it.' },
]
const detail = (document: object = vpn, jobs: object[] = [job()], parts: object[] = chunks) => ({
  status: 200,
  body: { document, jobs, chunks: parts },
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function signedInAs(account: Account) {
  const api = fakeApi({ signedIn: true })
  api.switchAccount(account)
  return api
}

const button = (name: string) => screen.getByRole('button', { name }) as HTMLButtonElement

describe('documents', () => {
  it('lists them for staff, who cannot change them', async () => {
    const api = signedInAs(other)
    const failed = { ...pending, id: 'doc-3', title: 'Broken', status: 'Failed', error: 'The PDF has no text.', latestJob: job('Failed') }
    api.onDocuments(() => page(pending, vpn, failed))
    renderAt('/knowledge')
    fireEvent.click(await screen.findByRole('link', { name: 'Documents' }))

    const row = async (title: string) => (await screen.findByRole('link', { name: title })).closest('li')!.textContent
    expect(await row('VPN guide')).toMatch(/Ready.*Everyone · 2 passages/)
    expect(await row('Printers')).toMatch(/Pending, waiting to be indexed.*Support staff only · 0 passages/)
    expect(await row('Broken')).toMatch(/Failed.*The PDF has no text\./)
    expect(screen.getByText('3 documents · Page 1 of 1')).toBeDefined()
    expect(screen.queryByRole('heading', { name: 'Add a document' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Knowledge base' }).getAttribute('aria-current')).toBe('page')
  })

  it('is not there for requesters', async () => {
    const api = fakeApi({ signedIn: true })
    renderAt('/knowledge/documents')
    await screen.findByRole('heading', { name: 'Dashboard' })
    expect(api.calls.some((call) => call.url.startsWith('/api/kb'))).toBe(false)
  })

  it('filters by status and page, and ignores an address that makes no sense', async () => {
    const api = signedInAs(other)
    api.onDocuments((_, url) => ({ status: 200, body: { items: [vpn], page: url.includes('page=2') ? 2 : 1, pageSize: 20, totalCount: 21 } }))
    renderAt('/knowledge/documents?status=Nonsense&page=-1')
    fireEvent.click(await screen.findByRole('link', { name: 'Next' }))
    expect(await screen.findByText('21 documents · Page 2 of 2')).toBeDefined()
    fireEvent.click(screen.getByRole('link', { name: 'Ready' }))
    await screen.findByText('21 documents · Page 1 of 2')

    expect(api.calls.map((call) => call.url).filter((url) => url.startsWith('/api/kb'))).toEqual([
      '/api/kb/documents',
      '/api/kb/documents?page=2',
      '/api/kb/documents?status=Ready',
    ])
  })

  it('says when there are none, and when they cannot be read', async () => {
    const api = signedInAs(other)
    api.onDocuments(() => page())
    api.setDataAvailable(false)
    renderAt('/knowledge/documents')
    await screen.findByText('The documents could not be loaded.')
    api.setDataAvailable(true)
    click('Try again')
    expect(await screen.findByText('The knowledge base has no documents yet.')).toBeDefined()
  })

  it('reads the list again while something is being indexed, and then stops', async () => {
    const api = signedInAs(other)
    let ready = false
    api.onDocuments(() => page(ready ? { ...pending, status: 'Ready', chunkCount: 4, latestJob: job() } : pending))
    renderAt('/knowledge/documents')
    await screen.findByText(/waiting to be indexed/)
    ready = true
    expect(await screen.findByText(/4 passages/, {}, { timeout: 5000 })).toBeDefined()

    const reads = api.calls.length
    await new Promise((resolve) => setTimeout(resolve, 3300))
    expect(api.calls.length).toBe(reads)
  }, 12_000)
})

describe('adding a document', () => {
  async function open(upload: { status: number; body?: unknown }) {
    const api = signedInAs(admin)
    let added = false
    api.onDocuments((method) => {
      if (method !== 'POST') return added ? page(pending) : page()
      added = upload.status === 201
      return upload
    })
    renderAt('/knowledge/documents')
    await screen.findByText('The knowledge base has no documents yet.')
    return api
  }
  const choose = (...files: File[]) => fireEvent.change(screen.getByLabelText('File'), { target: { files } })
  const file = new File(['# Printers'], 'printers.md', { type: 'text/markdown' })

  it('sends the form once, and shows the new document', async () => {
    const api = await open({ status: 201, body: pending })
    choose(file)
    type('Title (optional)', 'Printers')
    button('Add document').click()
    button('Add document').click()

    expect(await screen.findByText(/^Added: Printers\./)).toBeDefined()
    expect(await screen.findByRole('link', { name: 'Printers' })).toBeDefined()
    expect(api.writes()).toHaveLength(1)
    const { url, body } = api.writes()[0]
    expect(url).toBe('/api/kb/documents')
    expect(body).toMatchObject({ title: 'Printers', audience: 'Staff' })
    expect((body!.file as File).name).toBe('printers.md')
  })

  it('shows the list that was chosen while the document was being added', async () => {
    await open({ status: 201, body: pending })
    choose(file)
    click('Add document')
    fireEvent.click(screen.getByRole('link', { name: 'Pending' }))

    expect(await screen.findByText(/^Added: Printers\./)).toBeDefined()
    expect(await screen.findByRole('link', { name: 'Printers' })).toBeDefined()
    expect(screen.queryByText('Loading the documents…')).toBeNull()
  })

  it('refuses no file, an empty one and one that is too large, without sending it', async () => {
    const api = await open({ status: 201 })
    const large = new File(['x'], 'large.pdf')
    Object.defineProperty(large, 'size', { value: 6 * 1024 * 1024 })
    click('Add document')
    expect(await screen.findByText('Choose a file.')).toBeDefined()
    choose(new File([], 'empty.md'))
    click('Add document')
    expect(await screen.findByText('The file is empty.')).toBeDefined()
    choose(large)
    click('Add document')
    expect(await screen.findByText('The file is larger than 5 MB.')).toBeDefined()
    expect(api.writes()).toEqual([])
  })

  it('links to the document that already has the same file', async () => {
    await open({
      status: 409,
      body: { title: 'x', code: 'kb_document_duplicate', documentId: 'doc-1', documentTitle: 'VPN guide' },
    })
    choose(file)
    click('Add document')
    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe('The same file is already in the knowledge base: VPN guide.')
    expect(within(alert).getByRole('link').getAttribute('href')).toBe('/knowledge/documents/doc-1')
  })

  it('shows what the server says about a field', async () => {
    await open({ status: 400, body: { errors: { file: ['It is not a PDF.'] } } })
    choose(file)
    click('Add document')
    expect(await screen.findByText('It is not a PDF.')).toBeDefined()
    expect(screen.getByLabelText('File').getAttribute('aria-invalid')).toBe('true')
  })
})

describe('one document', () => {
  it('shows its passages as plain text, and its history', async () => {
    const api = signedInAs(other)
    api.onDocuments(() => detail(vpn, [job('Failed', { kind: 'Reindex', error: 'The model failed.' }), job()]))
    renderAt('/knowledge/documents/doc-1')

    await screen.findByRole('heading', { name: 'VPN guide' })
    expect(screen.getByText('Open <b>the</b> client.')).toBeDefined()
    expect(screen.getByText('2. Without a heading').textContent).toContain('page 3')
    expect(screen.getByText(/vpn\.md, 2\.0 KB/)).toBeDefined()
    const history = within(screen.getByRole('region', { name: 'Indexing history' }))
    expect(history.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      expect.stringMatching(/^Indexing again: failed.*The model failed\.$/),
      expect.stringMatching(/^Indexing: done/),
    ])
    expect(screen.queryByRole('button', { name: 'Delete…' })).toBeNull()
  })

  it('says when the passages are from before a failed indexing', async () => {
    const api = signedInAs(other)
    api.onDocuments(() => detail({ ...vpn, latestJob: job('Failed') }))
    renderAt('/knowledge/documents/doc-1')
    expect(await screen.findByText(/still uses the passages from before it/)).toBeDefined()
  })

  it('says when it does not exist', async () => {
    signedInAs(other).onDocuments(() => ({ status: 404, body: { code: 'kb_document_not_found' } }))
    renderAt('/knowledge/documents/doc-9')
    expect(await screen.findByText(/This document does not exist/)).toBeDefined()
  })

  it('stops asking about a document that somebody else deleted while it was being indexed', async () => {
    const api = signedInAs(other)
    let deleted = false
    api.onDocuments(() =>
      deleted ? { status: 404 } : { status: 200, body: { document: pending, jobs: [], chunks: [] } },
    )
    renderAt('/knowledge/documents/document-1')
    await screen.findByText(/waiting to be indexed/)
    deleted = true
    expect(await screen.findByText(/This document does not exist/, {}, { timeout: 5000 })).toBeDefined()

    const reads = api.calls.length
    await new Promise((resolve) => setTimeout(resolve, 3300))
    expect(api.calls.length).toBe(reads)
  }, 12_000)

  it('is deleted only after a confirmation, and the list says so', async () => {
    const api = signedInAs(admin)
    api.onDocuments((method, url) =>
      method === 'DELETE' ? { status: 204 } : url.endsWith('doc-1') ? detail() : page(),
    )
    renderAt('/knowledge/documents/doc-1')
    fireEvent.click(await screen.findByRole('button', { name: 'Delete…' }))
    expect(document.activeElement).toBe(button('Cancel'))
    expect(screen.getByRole('group', { name: /^Delete/ }).textContent).toContain('Delete “VPN guide”')
    click('Cancel')
    expect(document.activeElement).toBe(button('Delete…'))
    expect(api.writes()).toEqual([])

    click('Delete…')
    button('Confirm: delete').click()
    button('Confirm: delete').click()

    expect(await screen.findByText('Deleted: VPN guide.')).toBeDefined()
    expect(api.writes()).toMatchObject([{ method: 'DELETE', url: '/api/kb/documents/doc-1' }])
  })

  it('links to the ticket it was made from', async () => {
    const api = signedInAs(admin)
    api.onDocuments(() => detail({ ...vpn, audience: 'Staff', sourceTicket: { id: 'ticket-7', number: 7 } }))
    renderAt('/knowledge/documents/doc-1')

    const link = await screen.findByRole('link', { name: 'ticket #7' })
    expect(link.getAttribute('href')).toBe('/tickets/ticket-7')
    click('Delete…')
    expect(screen.getByText(/Its ticket can then be published again\./)).toBeDefined()
  })

  it('handles a document that somebody else deleted first', async () => {
    const api = signedInAs(admin)
    let gone = false
    api.onDocuments((method) => {
      if (method === 'DELETE') gone = true
      return gone ? { status: 404, body: { code: 'kb_document_not_found' } } : detail()
    })
    renderAt('/knowledge/documents/doc-1')
    fireEvent.click(await screen.findByRole('button', { name: 'Delete…' }))
    click('Confirm: delete')
    expect((await screen.findByText(/This document does not exist/)).getAttribute('role')).toBe('alert')
    expect(screen.queryByRole('button', { name: /delete/i })).toBeNull()
  })

  it('is indexed again, which cannot be asked for twice', async () => {
    const api = signedInAs(admin)
    let queued = false
    api.onDocuments((method) => {
      if (method === 'POST') {
        queued = true
        return { status: 202, body: job('Queued') }
      }
      return detail(queued ? { ...vpn, latestJob: job('Queued', { kind: 'Reindex' }) } : vpn)
    })
    renderAt('/knowledge/documents/doc-1')
    fireEvent.click(await screen.findByRole('button', { name: 'Index again' }))

    const message = await screen.findByText(/^Queued to be indexed again/)
    await waitFor(() => expect(document.activeElement).toBe(message))
    expect(await screen.findByText(/Ready, waiting to be indexed/)).toBeDefined()
    await waitFor(() => expect(button('Delete…').disabled).toBe(false))
    expect(button('Index again').disabled).toBe(true)
    expect(api.writes()).toMatchObject([{ url: '/api/kb/documents/doc-1/reindex' }])
  })

  it('explains a refusal, and shows the document as it is now', async () => {
    const api = signedInAs(admin)
    let refused = false
    api.onDocuments((method) => {
      if (method === 'POST') {
        refused = true
        return { status: 409, body: { code: 'kb_job_open' } }
      }
      return detail(refused ? { ...vpn, latestJob: job('Running') } : vpn)
    })
    renderAt('/knowledge/documents/doc-1')
    fireEvent.click(await screen.findByRole('button', { name: 'Index again' }))
    expect((await screen.findByRole('alert')).textContent).toMatch(/already waiting to be indexed/)
    expect(await screen.findByText(/Ready, being indexed/)).toBeDefined()
  })
})
