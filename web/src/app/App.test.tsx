import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { App } from './App'

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status })

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('system status', () => {
  it.each([
    [json(200, { database: 'Reachable' }), 'API and database are available'],
    [json(503, { database: 'Unreachable' }), 'API is running, but the database is unreachable'],
    [new Response('Bad gateway', { status: 502 }), 'API is unreachable'],
  ])('shows what the API reports', async (response, message) => {
    const fetchMock = vi.fn().mockResolvedValue(response)
    vi.stubGlobal('fetch', fetchMock)

    render(<App />)

    expect(await screen.findByText(message, { exact: false })).toBeDefined()
    expect(fetchMock).toHaveBeenCalledWith('/api/health', expect.anything())
  })

  it('checks again on demand', async () => {
    vi.stubGlobal(
      'fetch',
      vi
        .fn()
        .mockRejectedValueOnce(new TypeError('network error'))
        .mockResolvedValueOnce(json(200, { database: 'Reachable' })),
    )
    render(<App />)
    await screen.findByText('API is unreachable', { exact: false })

    fireEvent.click(screen.getByRole('button', { name: 'Check again' }))

    expect(await screen.findByText('API and database are available', { exact: false })).toBeDefined()
  })
})
