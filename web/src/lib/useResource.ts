import { useEffect, useState } from 'react'
import { useSession } from '../features/auth/sessionContext'

type Result<T> = { data: T; error?: undefined } | { data?: undefined; error: unknown }

/** Loads private data for the account on screen. Data from a previous address is never shown. */
export function useResource<T>(url: string) {
  const { read } = useSession()
  const [attempt, setAttempt] = useState(0)
  const [loaded, setLoaded] = useState<{ key: string; result: Result<T> }>()
  const key = `${attempt} ${url}`

  useEffect(() => {
    let active = true
    read<T>(url).then(
      (data) => {
        if (active) setLoaded({ key, result: { data } })
      },
      (error: unknown) => {
        if (active) setLoaded({ key, result: { error } })
      },
    )
    return () => {
      active = false
    }
  }, [read, url, key])

  const result = loaded?.key === key ? loaded.result : undefined

  return {
    loading: !result,
    data: result?.data,
    error: result?.error,
    retry: () => setAttempt((current) => current + 1),
  }
}
