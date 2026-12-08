import axios from 'axios'
import { refreshSession, type LoginResponse } from '../../api/auth'

// Only says that this browser signed in, so a reload knows to ask the server. It holds no secret:
// the refresh token is in a cookie that scripts cannot read.
const HINT = 'ccms.signedIn'

export function hasSessionHint() {
  try { return localStorage.getItem(HINT) === '1' } catch { return false }
}

export function setSessionHint(signedIn: boolean) {
  try {
    if (signedIn) localStorage.setItem(HINT, '1')
    else localStorage.removeItem(HINT)
  } catch { /* storage unavailable */ }
}

let pending: Promise<LoginResponse> | undefined

/**
 * Asks for a new access token. Each refresh token works once, so requests are made one at a time:
 * callers in this tab share one request, and other tabs wait for the lock.
 */
export function refreshOnce(): Promise<LoginResponse> {
  pending ??= (async () => {
    try {
      return navigator.locks
        ? await navigator.locks.request('ccms-refresh', () => refreshSession())
        : await refreshSession()
    } finally {
      pending = undefined
    }
  })()
  return pending
}

/** True when the server could not answer, so the session may still be good. */
export function isTemporaryFailure(error: unknown) {
  if (!axios.isAxiosError(error)) return false
  const status = error.response?.status
  return status === undefined || status === 408 || status === 429 || status >= 500
}
