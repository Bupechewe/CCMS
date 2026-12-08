import { useEffect, useMemo, useRef, type ReactNode } from 'react'
import { useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { useAuth } from '../../stores/auth/useAuth'
import { startLiveConnection, type LiveConnection, type LiveSignal, type LiveTarget, type LiveTransport } from './live-connection'
import { LiveUpdatesContext, type LiveUpdatesValue } from './live-context'

// Loaded only after sign-in, so the library is not part of the first page.
async function createHubTransport(): Promise<LiveTransport> {
  const { HubConnectionBuilder, LogLevel } = await import('@microsoft/signalr')
  return new HubConnectionBuilder()
    .withUrl(`${apiClient.defaults.baseURL}/hubs/live`, {
      withCredentials: false,
      accessTokenFactory: () => String(apiClient.defaults.headers.common.Authorization ?? '').replace(/^Bearer /, ''),
    })
    .configureLogging(LogLevel.None)
    .build()
}

const organizationViews = ['workspace', 'work-queue', 'workspace-activity']

function refresh(queryClient: QueryClient, signal: LiveSignal) {
  const invalidate = (queryKey: unknown[]) => void queryClient.invalidateQueries({ queryKey })
  if (signal.type === 'inbox') return invalidate(['notifications'])
  const { organizationId } = signal
  if (signal.type === 'queue') {
    organizationViews.forEach((view) => invalidate(['organization', organizationId, view]))
    return invalidate(['complaints', organizationId])
  }
  const { complaintId } = signal
  for (const name of ['complaint', 'complaint-messages', 'complaint-lifecycle', 'complaint-priority-history'])
    invalidate([name, organizationId, complaintId])
  invalidate(['organization', organizationId, 'complaint-activity', complaintId])
  invalidate(['organization', organizationId, 'complaint-sla', complaintId])
}

const liveQueries = new Set([
  'notifications', 'complaints', 'complaint', 'complaint-messages', 'complaint-lifecycle',
  'complaint-priority-history', 'my-complaints',
])

function refreshEverythingLive(queryClient: QueryClient) {
  void queryClient.invalidateQueries({
    predicate: ({ queryKey }) => liveQueries.has(String(queryKey[0])) || (queryKey[0] === 'organization' &&
      [...organizationViews, 'complaint-activity', 'complaint-sla'].includes(String(queryKey[2]))),
  })
}

export function LiveUpdatesProvider({ children, createTransport = createHubTransport }: {
  children: ReactNode
  createTransport?: () => Promise<LiveTransport>
}) {
  const queryClient = useQueryClient()
  const userId = useAuth().user?.id
  const connection = useRef<LiveConnection>(undefined)
  // Pages may start watching before the connection exists, so their wishes are kept here.
  const watched = useRef(new Map<{ target: LiveTarget }, () => void>())
  const listeners = useRef(new Set<(signal: LiveSignal | undefined) => void>())

  const value = useMemo<LiveUpdatesValue>(() => ({
    watch(target) {
      const entry = { target }
      watched.current.set(entry, connection.current?.watch(target) ?? (() => undefined))
      return () => {
        watched.current.get(entry)?.()
        watched.current.delete(entry)
      }
    },
    listen(listener) {
      listeners.current.add(listener)
      return () => void listeners.current.delete(listener)
    },
  }), [])

  useEffect(() => {
    if (userId === undefined) return
    const live = startLiveConnection({
      createTransport,
      onSignal: (signal) => {
        refresh(queryClient, signal)
        listeners.current.forEach((listener) => listener(signal))
      },
      onResync: () => {
        refreshEverythingLive(queryClient)
        listeners.current.forEach((listener) => listener(undefined))
      },
    })
    connection.current = live
    const wishes = watched.current
    wishes.forEach((_, entry) => wishes.set(entry, live.watch(entry.target)))
    return () => {
      connection.current = undefined
      live.stop()
    }
  }, [userId, queryClient, createTransport])

  return <LiveUpdatesContext.Provider value={value}>{children}</LiveUpdatesContext.Provider>
}
