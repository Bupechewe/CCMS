import { randomId } from './random-id'

/** Keys of submissions that have not succeeded yet, by what was being submitted. Kept in memory only. */
const pending = new Map<string, string>()

/**
 * Sends a create request with an Idempotency-Key. Trying the same content again after a failure reuses
 * the key, so the server returns the first result instead of creating a second record. A success
 * forgets the key, so deliberately sending the same content again creates a new record.
 */
export async function withRetryKey<T>(content: unknown, send: (headers: { 'Idempotency-Key': string }) => Promise<T>): Promise<T> {
  const fingerprint = JSON.stringify(content)
  const key = pending.get(fingerprint) ?? randomId()
  pending.set(fingerprint, key)
  if (pending.size > 20) pending.delete(pending.keys().next().value!)

  const result = await send({ 'Idempotency-Key': key })
  pending.delete(fingerprint)
  return result
}
