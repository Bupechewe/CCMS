import { AxiosError, AxiosHeaders } from 'axios'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { errorReference } from '../components/ui/errors'
import { reportClientError, scrubMessage, scrubRoute } from './error-report'
import { withRetryKey } from './retry-key'

afterEach(() => vi.unstubAllGlobals())

describe('retry keys', () => {
  it('reuses the key after a failure and takes a new one after a success', async () => {
    const keys: string[] = []
    const send = (fail: boolean) => (headers: { 'Idempotency-Key': string }) => {
      keys.push(headers['Idempotency-Key'])
      return fail ? Promise.reject(new Error('offline')) : Promise.resolve('ok')
    }

    await expect(withRetryKey(['message', 'hello'], send(true))).rejects.toThrow('offline')
    await withRetryKey(['message', 'hello'], send(false))
    await withRetryKey(['message', 'hello'], send(false))

    expect(keys[1]).toBe(keys[0])
    expect(keys[2]).not.toBe(keys[0])
    expect(keys[0]).toMatch(/^[0-9a-f]{32}$/)
  })

  it('gives different content a different key', async () => {
    const keys: string[] = []
    const fail = (headers: { 'Idempotency-Key': string }) => {
      keys.push(headers['Idempotency-Key'])
      return Promise.reject(new Error('offline'))
    }

    await expect(withRetryKey(['message', 'one'], fail)).rejects.toThrow()
    await expect(withRetryKey(['message', 'two'], fail)).rejects.toThrow()

    expect(keys[0]).not.toBe(keys[1])
  })
})

describe('client error reports', () => {
  it('removes personal data, credentials and identifiers', () => {
    const scrubbed = scrubMessage('Failed for jane@example.com at /x?token=abc CMP-ABC123 eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0 0971234567')

    for (const secret of ['jane@example.com', 'token=abc', 'CMP-ABC123', 'eyJhbGci', '0971234567'])
      expect(scrubbed).not.toContain(secret)
    expect(scrubRoute('/public/complaints/CMP-ABC123/confirmation')).toBe('/public/complaints/:reference/confirmation')
    expect(scrubRoute('/complaints/42')).toBe('/complaints/:id')
  })

  it('sends only the four allowed fields, once per distinct failure', () => {
    const send = vi.fn<typeof fetch>(() => Promise.resolve(new Response(null, { status: 204 })))
    vi.stubGlobal('fetch', send)

    const reference = reportClientError(new Error('Widget broke'))
    reportClientError(new Error('Widget broke'))

    expect(send).toHaveBeenCalledTimes(1)
    const body = JSON.parse(send.mock.calls[0][1]!.body as string) as Record<string, string>
    expect(Object.keys(body).sort()).toEqual(['build', 'correlationId', 'message', 'route'])
    expect(body.correlationId).toBe(reference)
  })
})

describe('error references', () => {
  it('reads the reference from the body, then from the header', () => {
    const failure = (data: unknown, headers: Record<string, string>) => new AxiosError('x', undefined, undefined, {},
      { status: 500, statusText: '', data, headers, config: { headers: new AxiosHeaders() } })

    expect(errorReference(failure({ errorReference: 'from-body' }, { 'x-correlation-id': 'from-header' }))).toBe('from-body')
    expect(errorReference(failure('', { 'x-correlation-id': 'from-header' }))).toBe('from-header')
    expect(errorReference(new Error('local'))).toBeUndefined()
  })
})
