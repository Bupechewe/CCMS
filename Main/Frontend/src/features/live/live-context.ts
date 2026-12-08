import { createContext, useContext, useEffect, useState } from 'react'
import type { LiveSignal, LiveTarget } from './live-connection'

export interface LiveUpdatesValue {
  watch: (target: LiveTarget) => () => void
  /** Also called when everything should be reloaded, as `undefined`. */
  listen: (listener: (signal: LiveSignal | undefined) => void) => () => void
}

const idle: LiveUpdatesValue = { watch: () => () => undefined, listen: () => () => undefined }

export const LiveUpdatesContext = createContext<LiveUpdatesValue>(idle)

/** Follows the organization's queue while the caller is mounted. */
export function useLiveQueue(organizationId: number | undefined) {
  const { watch } = useContext(LiveUpdatesContext)
  useEffect(() => {
    if (organizationId === undefined) return
    return watch({ type: 'queue', organizationId })
  }, [watch, organizationId])
}

/**
 * Follows one open complaint. The returned number grows with each change, for content that is
 * loaded outside the query cache.
 */
export function useLiveComplaint(organizationId: number | undefined, complaintId: number | undefined): number {
  const { watch, listen } = useContext(LiveUpdatesContext)
  const [version, setVersion] = useState(0)
  useEffect(() => {
    if (organizationId === undefined || complaintId === undefined) return
    const unwatch = watch({ type: 'complaint', organizationId, complaintId })
    const unlisten = listen((signal) => {
      if (!signal || (signal.type === 'complaint' && signal.complaintId === complaintId))
        setVersion((current) => current + 1)
    })
    return () => {
      unwatch()
      unlisten()
    }
  }, [watch, listen, organizationId, complaintId])
  return version
}
