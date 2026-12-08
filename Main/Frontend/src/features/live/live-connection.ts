/**
 * Keeps the live connection open. Signals say only that something changed; the caller refetches
 * through the normal API. While there is no connection the caller is asked to refetch slowly
 * instead, and nothing is shown to the person.
 */

export type LiveSignal =
  | { type: 'inbox' }
  | { type: 'queue'; organizationId: number }
  | { type: 'complaint'; organizationId: number; complaintId: number }

export type LiveTarget =
  | { type: 'queue'; organizationId: number }
  | { type: 'complaint'; organizationId: number; complaintId: number }

/** The part of a SignalR HubConnection that is used here. */
export interface LiveTransport {
  on(event: string, handler: (payload?: { organizationId: number; complaintId?: number }) => void): void
  onclose(handler: () => void): void
  start(): Promise<void>
  stop(): Promise<void>
  invoke(method: string, ...args: number[]): Promise<unknown>
}

export interface LiveOptions {
  createTransport: () => Promise<LiveTransport>
  onSignal: (signal: LiveSignal) => void
  /** Refetch everything on screen: signals may have been missed. */
  onResync: () => void
  fallbackMs?: number
  retryMs?: number[]
}

export function startLiveConnection({
  createTransport, onSignal, onResync, fallbackMs = 30_000, retryMs = [2_000, 5_000, 15_000, 30_000, 60_000],
}: LiveOptions) {
  const wanted = new Map<string, { target: LiveTarget; count: number }>()
  let transport: LiveTransport | undefined
  let connected = false
  let stopped = false
  let everConnected = false
  let attempt = 0
  let retry: ReturnType<typeof setTimeout> | undefined
  let fallback: ReturnType<typeof setInterval> | undefined

  const key = (target: LiveTarget) => target.type === 'queue'
    ? `queue:${target.organizationId}`
    : `complaint:${target.organizationId}:${target.complaintId}`

  // The server refuses anything the person may not view; there is nothing to say about that here.
  const invoke = (method: string, ...args: number[]) => {
    if (connected) void transport?.invoke(method, ...args).catch(() => undefined)
  }
  const join = (target: LiveTarget) => target.type === 'queue'
    ? invoke('JoinQueue', target.organizationId)
    : invoke('JoinComplaint', target.organizationId, target.complaintId)
  const leave = (target: LiveTarget) => target.type === 'queue'
    ? invoke('LeaveQueue', target.organizationId)
    : invoke('LeaveComplaint', target.complaintId)

  function disconnected() {
    connected = false
    if (stopped) return
    fallback ??= setInterval(onResync, fallbackMs)
    clearTimeout(retry)
    retry = setTimeout(() => void connect(), retryMs[Math.min(attempt++, retryMs.length - 1)])
  }

  async function connect() {
    if (stopped) return
    try {
      if (!transport) {
        transport = await createTransport()
        if (stopped) return
        transport.on('inboxChanged', () => onSignal({ type: 'inbox' }))
        transport.on('queueChanged', (payload) =>
          onSignal({ type: 'queue', organizationId: payload!.organizationId }))
        transport.on('complaintChanged', (payload) =>
          onSignal({ type: 'complaint', organizationId: payload!.organizationId, complaintId: payload!.complaintId! }))
        transport.onclose(disconnected)
      }
      await transport.start()
      if (stopped) {
        await transport.stop()
        return
      }
      connected = true
      attempt = 0
      clearInterval(fallback)
      fallback = undefined
      wanted.forEach(({ target }) => join(target))
      // Anything that happened while away is picked up now. The first connection follows a fresh load.
      if (everConnected) onResync()
      everConnected = true
    } catch {
      disconnected()
    }
  }

  void connect()

  return {
    /** Follows a queue or an open complaint until the returned function is called. */
    watch(target: LiveTarget): () => void {
      const id = key(target)
      const entry = wanted.get(id) ?? { target, count: 0 }
      entry.count += 1
      wanted.set(id, entry)
      if (entry.count === 1) join(target)
      let released = false
      return () => {
        if (released) return
        released = true
        entry.count -= 1
        if (entry.count > 0) return
        wanted.delete(id)
        leave(target)
      }
    },
    stop() {
      stopped = true
      connected = false
      clearTimeout(retry)
      clearInterval(fallback)
      void transport?.stop().catch(() => undefined)
    },
  }
}

export type LiveConnection = ReturnType<typeof startLiveConnection>
