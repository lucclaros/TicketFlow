import { useCallback, useEffect, useRef, useState } from 'react'
import { useSession } from '../features/auth/sessionContext'

type Loaded<T> = { url: string; data?: T; error?: unknown }

/**
 * Loads private data for the account on screen. Data from a previous address is never shown, while a
 * reload keeps the current data until the new one arrives, so what the user is typing survives it.
 */
export function useResource<T>(url: string) {
  const { read } = useSession()
  const [loaded, setLoaded] = useState<Loaded<T>>()
  // Only the latest request may write the result.
  const latest = useRef(0)
  // An action can end after the page moved to another address. What it reloads or writes is then
  // about the old one, and must not get in the way of the new one's request.
  const shown = useRef(url)

  /** Resolves to false when the data could not be loaded. */
  const load = useCallback((): Promise<boolean> => {
    if (shown.current !== url) return Promise.resolve(true)
    const request = ++latest.current
    return read<T>(url).then(
      (data) => {
        if (request === latest.current) setLoaded({ url, data })
        return true
      },
      (error: unknown) => {
        if (request !== latest.current) return false
        setLoaded((previous) => ({
          url,
          data: previous?.url === url ? previous.data : undefined,
          error,
        }))
        return false
      },
    )
  }, [read, url])

  /** Makes any request still in flight irrelevant. */
  const supersede = useCallback(() => {
    latest.current++
  }, [])

  useEffect(() => {
    shown.current = url
    void load()
    return supersede
  }, [url, load, supersede])

  const current = loaded?.url === url ? loaded : undefined

  return {
    loading: !current,
    data: current?.data,
    error: current?.error,
    reload: load,
    retry: () => {
      setLoaded(undefined)
      void load()
    },
    /** Replaces the data with what a write returned. */
    set: (data: T) => {
      if (shown.current !== url) return
      supersede()
      setLoaded({ url, data })
    },
  }
}
