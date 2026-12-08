import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { startLiveConnection, type LiveTransport } from './live-connection'

function fakeTransport() {
  const handlers = new Map<string, (payload?: { organizationId: number; complaintId?: number }) => void>()
  let closed = () => {}
  const transport = {
    on: vi.fn((event: string, handler: (payload?: { organizationId: number; complaintId?: number }) => void) => {
      handlers.set(event, handler)
    }),
    onclose: vi.fn((handler: () => void) => { closed = handler }),
    start: vi.fn<() => Promise<void>>().mockResolvedValue(undefined),
    stop: vi.fn().mockResolvedValue(undefined),
    invoke: vi.fn().mockResolvedValue(undefined),
  } satisfies LiveTransport
  return {
    transport,
    emit: (event: string, payload?: { organizationId: number; complaintId?: number }) => handlers.get(event)!(payload),
    drop: () => closed(),
  }
}

function start(fake: ReturnType<typeof fakeTransport>) {
  const onSignal = vi.fn()
  const onResync = vi.fn()
  const live = startLiveConnection({
    createTransport: () => Promise.resolve(fake.transport),
    onSignal, onResync, fallbackMs: 30_000, retryMs: [1_000, 5_000],
  })
  return { live, onSignal, onResync }
}

const settle = (ms = 0) => vi.advanceTimersByTimeAsync(ms)

beforeEach(() => vi.useFakeTimers())
afterEach(() => vi.useRealTimers())

describe('live connection', () => {
  it('passes signals on and does not refetch on a timer while connected', async () => {
    const fake = fakeTransport()
    const { live, onSignal, onResync } = start(fake)
    await settle()

    fake.emit('inboxChanged')
    fake.emit('complaintChanged', { organizationId: 1, complaintId: 2 })
    await settle(120_000)

    expect(onSignal.mock.calls).toEqual([[{ type: 'inbox' }], [{ type: 'complaint', organizationId: 1, complaintId: 2 }]])
    expect(onResync).not.toHaveBeenCalled()
    live.stop()
  })

  it('refetches slowly while disconnected, reconnects by itself, rejoins and catches up', async () => {
    const fake = fakeTransport()
    const { live, onResync } = start(fake)
    live.watch({ type: 'complaint', organizationId: 1, complaintId: 2 })
    await settle()
    expect(fake.transport.invoke).toHaveBeenCalledWith('JoinComplaint', 1, 2)

    fake.transport.invoke.mockClear()
    fake.transport.start.mockRejectedValue(new Error('offline'))
    fake.drop()
    await settle(60_000)
    expect(onResync).toHaveBeenCalledTimes(2)
    expect(fake.transport.start.mock.calls.length).toBeGreaterThan(2)

    fake.transport.start.mockResolvedValue(undefined)
    await settle(5_000)
    expect(fake.transport.invoke).toHaveBeenCalledWith('JoinComplaint', 1, 2)
    const afterReconnect = onResync.mock.calls.length

    await settle(120_000)
    expect(onResync).toHaveBeenCalledTimes(afterReconnect)
    live.stop()
  })

  it('stays quiet when it can never connect', async () => {
    const fake = fakeTransport()
    fake.transport.start.mockRejectedValue(new Error('blocked'))
    const { live, onSignal, onResync } = start(fake)

    await settle(65_000)

    expect(onResync).toHaveBeenCalledTimes(2)
    expect(onSignal).not.toHaveBeenCalled()
    live.stop()
  })

  it('ignores a refused join and leaves when nothing is watching', async () => {
    const fake = fakeTransport()
    fake.transport.invoke.mockRejectedValue(new Error('refused'))
    const { live } = start(fake)
    await settle()

    const first = live.watch({ type: 'queue', organizationId: 4 })
    const second = live.watch({ type: 'queue', organizationId: 4 })
    first()
    expect(fake.transport.invoke.mock.calls).toEqual([['JoinQueue', 4]])
    second()
    expect(fake.transport.invoke).toHaveBeenLastCalledWith('LeaveQueue', 4)
    await settle()
    live.stop()
  })

  it('stops for good: no retries or refetches after sign-out', async () => {
    const fake = fakeTransport()
    const { live, onResync } = start(fake)
    await settle()

    live.stop()
    fake.drop()
    await settle(120_000)

    expect(fake.transport.stop).toHaveBeenCalled()
    expect(fake.transport.start).toHaveBeenCalledTimes(1)
    expect(onResync).not.toHaveBeenCalled()
  })
})
