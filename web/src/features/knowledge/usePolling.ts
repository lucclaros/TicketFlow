import { useEffect } from 'react'

const pollMs = 3000

/** Reads the page's data again, while the worker has something to do that will change it. */
export function usePolling(active: boolean, reload: () => Promise<boolean>) {
  useEffect(() => {
    if (!active) return
    let timer: ReturnType<typeof setTimeout>
    let stopped = false
    const next = () => {
      timer = setTimeout(() => {
        void reload().then(() => {
          if (!stopped) next()
        })
      }, pollMs)
    }
    next()
    return () => {
      stopped = true
      clearTimeout(timer)
    }
  }, [active, reload])
}
