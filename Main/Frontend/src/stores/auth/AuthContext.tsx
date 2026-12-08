import { useCallback, useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import type { InternalAxiosRequestConfig } from 'axios'
import type { AuthenticatedUser, LoginResponse } from '../../api/auth'
import { apiClient, setAccessToken } from '../../api/client'
import { AuthContext } from './auth-context'
import { hasSessionHint, isTemporaryFailure, refreshOnce, setSessionHint } from './session-refresh'
import SessionGate from './SessionGate'

interface Session {
  user: AuthenticatedUser
  expiresAt: number
}

type RetriableRequest = InternalAxiosRequestConfig & { retriedAfterRefresh?: boolean }

const RENEW_BEFORE_MS = 60_000

function currentAuthorization() {
  return apiClient.defaults.headers.common.Authorization
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(null)
  const [restore, setRestore] = useState<'restoring' | 'unreachable' | 'ready'>(
    () => hasSessionHint() ? 'restoring' : 'ready')
  const queryClient = useQueryClient()
  // Raised by every sign-in and sign-out, so a late refresh cannot bring an ended session back.
  const generation = useRef(0)
  const userId = useRef<number | undefined>(undefined)
  const replacedAuthorization = useRef<unknown>(undefined)

  const signOut = useCallback(() => {
    generation.current += 1
    userId.current = undefined
    replacedAuthorization.current = undefined
    setSessionHint(false)
    setAccessToken(null)
    setSession(null)
    queryClient.clear()
  }, [queryClient])

  // A session that ends by itself (rather than by choice) is explained on the sign-in page.
  const expire = useCallback(() => {
    try { sessionStorage.setItem('ccms.sessionExpired', '1') } catch { /* storage unavailable */ }
    signOut()
  }, [signOut])

  const apply = useCallback((response: LoginResponse) => {
    const expiresAt = Date.parse(response?.expiresAt)

    if (
      !Number.isFinite(expiresAt) ||
      expiresAt <= Date.now() ||
      !response.accessToken ||
      response.tokenType.toLowerCase() !== 'bearer'
    ) {
      throw new Error('The server returned an invalid authentication session.')
    }

    setAccessToken(response.accessToken)
    userId.current = response.user.id
    setSessionHint(true)
    setSession({ user: response.user, expiresAt })
  }, [])

  const signIn = useCallback(
    (response: LoginResponse) => {
      generation.current += 1
      replacedAuthorization.current = undefined
      try {
        apply(response)
      } catch (error) {
        signOut()
        throw error
      }
    },
    [apply, signOut],
  )

  const updateUser = useCallback((patch: Partial<AuthenticatedUser>) => {
    setSession((current) => current && { ...current, user: { ...current.user, ...patch } })
  }, [])

  // A session can come to owe an acceptance, for example on joining an organization with its own terms.
  useEffect(() => {
    const interceptor = apiClient.interceptors.response.use(undefined, (error) => {
      if (error.response?.status === 403 && error.response.data?.code === 'terms_acceptance_required')
        updateUser({ termsAcceptanceRequired: true })
      return Promise.reject(error)
    })
    return () => apiClient.interceptors.response.eject(interceptor)
  }, [updateUser])

  /** Resolves true with a fresh token, false when the session is over, and throws when it could not tell. */
  const renew = useCallback(async () => {
    const started = generation.current
    try {
      const response = await refreshOnce()
      if (started !== generation.current) return false
      // Another tab signed in as somebody else; nothing of this account's may carry over.
      if (userId.current !== undefined && response.user.id !== userId.current) {
        expire()
        return false
      }
      const previous = currentAuthorization()
      apply(response)
      if (previous !== currentAuthorization()) replacedAuthorization.current = previous
      return true
    } catch (error) {
      if (started !== generation.current) return false
      if (isTemporaryFailure(error)) throw error
      expire()
      return false
    }
  }, [apply, expire])

  const restoreSession = useCallback(() => {
    setRestore('restoring')
    renew().then(() => setRestore('ready'), () => setRestore('unreachable'))
  }, [renew])

  useEffect(() => {
    if (!hasSessionHint()) return
    Promise.resolve().then(renew).then(() => setRestore('ready'), () => setRestore('unreachable'))
  }, [renew])

  useEffect(() => {
    const interceptor = apiClient.interceptors.response.use(undefined, async (error) => {
      const request = error.config as RetriableRequest | undefined
      const sent = request?.headers?.get?.('Authorization')
      if (error.response?.status !== 401 || !request || !sent || request.url === '/auth/refresh')
        return Promise.reject(error)

      const resend = () => {
        request.retriedAfterRefresh = true
        request.headers.set('Authorization', String(currentAuthorization()))
        return apiClient(request)
      }

      if (sent !== currentAuthorization()) {
        // The token was renewed while this request was on its way; anything older is from a past session.
        return sent === replacedAuthorization.current && !request.retriedAfterRefresh ? resend() : Promise.reject(error)
      }
      if (request.retriedAfterRefresh) {
        expire()
        return Promise.reject(error)
      }
      const renewed = await renew().catch(() => false)
      return renewed ? resend() : Promise.reject(error)
    })
    return () => apiClient.interceptors.response.eject(interceptor)
  }, [expire, renew])

  useEffect(() => {
    if (!session) return

    let cancelled = false
    let timer: number
    const remaining = () => Math.max(0, session.expiresAt - Date.now())

    timer = window.setTimeout(() => {
      renew().catch(() => {
        if (cancelled) return
        // The server is unreachable: keep working until the token runs out, then try one last time.
        timer = window.setTimeout(() => void renew().catch(expire), remaining())
      })
    }, Math.max(remaining() - RENEW_BEFORE_MS, remaining() / 2))

    return () => {
      cancelled = true
      window.clearTimeout(timer)
    }
  }, [session, renew, expire])

  return (
    <AuthContext.Provider
      value={{
        user: session?.user ?? null,
        isAuthenticated: session !== null,
        signIn,
        signOut,
        updateUser,
      }}
    >
      {restore === 'ready' ? children : <SessionGate unreachable={restore === 'unreachable'} onRetry={restoreSession} />}
    </AuthContext.Provider>
  )
}
