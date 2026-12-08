import { isAxiosError } from 'axios'

export type FailureKind = 'network' | 'session' | 'access' | 'not-found' | 'server' | 'other'

export function failureKind(error: unknown): FailureKind {
  if (!isAxiosError(error)) return 'other'
  if (!error.response) return error.code === 'ERR_CANCELED' ? 'other' : 'network'
  const status = error.response.status
  if (status === 401) return 'session'
  if (status === 403) return 'access'
  if (status === 404) return 'not-found'
  if (status >= 500) return 'server'
  return 'other'
}

const messages: Record<Exclude<FailureKind, 'other'>, string> = {
  network: 'We could not reach the server. Check your connection and try again.',
  session: 'Your session has ended. Sign in again to continue.',
  access: 'Your role does not allow this. Ask an organization administrator if you need access.',
  'not-found': 'This item no longer exists or has moved.',
  server: 'The server had a problem. Try again in a moment.',
}

/** A plain-language explanation of why a request failed, or the caller's own text when the cause is unclear. */
export function failureMessage(error: unknown, fallback: string): string {
  const kind = failureKind(error)
  return kind === 'other' ? fallback : messages[kind]
}

/** The identifier the API gave this failure, if it answered at all. */
export function errorReference(error: unknown): string | undefined {
  if (!isAxiosError(error) || !error.response) return undefined
  const data = error.response.data as { errorReference?: unknown } | undefined
  const value = data?.errorReference ?? error.response.headers?.['x-correlation-id']
  return typeof value === 'string' && value ? value : undefined
}

/** Retrying only helps when the problem may pass by itself. */
export function canRetry(error: unknown): boolean {
  const kind = failureKind(error)
  return kind !== 'access' && kind !== 'not-found' && kind !== 'session'
}
