import { useCallback, useEffect, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import type { AuthenticatedUser, LoginResponse } from '../../api/auth'
import { apiClient, setAccessToken } from '../../api/client'
import { AuthContext } from './auth-context'

interface Session {
  user: AuthenticatedUser
  expiresAt: number
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(null)
  const queryClient = useQueryClient()

  const signOut = useCallback(() => {
    setAccessToken(null)
    setSession(null)
    queryClient.clear()
  }, [queryClient])

  // A session that ends by itself (rather than by choice) is explained on the sign-in page.
  const expire = useCallback(() => {
    try { sessionStorage.setItem('ccms.sessionExpired', '1') } catch { /* storage unavailable */ }
    signOut()
  }, [signOut])

  const signIn = useCallback(
    (response: LoginResponse) => {
      const expiresAt = Date.parse(response.expiresAt)

      if (
        !Number.isFinite(expiresAt) ||
        expiresAt <= Date.now() ||
        !response.accessToken ||
        response.tokenType.toLowerCase() !== 'bearer'
      ) {
        signOut()
        throw new Error('The server returned an invalid authentication session.')
      }

      setAccessToken(response.accessToken)
      setSession({ user: response.user, expiresAt })
    },
    [signOut],
  )

  useEffect(() => {
    const interceptor = apiClient.interceptors.response.use(undefined, (error) => {
      const sentToken = error.config?.headers?.get?.('Authorization')
      if (error.response?.status === 401 && sentToken && sentToken === apiClient.defaults.headers.common.Authorization)
        expire()
      return Promise.reject(error)
    })
    return () => apiClient.interceptors.response.eject(interceptor)
  }, [expire])

  useEffect(() => {
    if (!session) return

    const remaining = Math.max(0, session.expiresAt - Date.now())
    const timeout = window.setTimeout(expire, remaining)

    return () => window.clearTimeout(timeout)
  }, [session, expire])

  return (
    <AuthContext.Provider
      value={{
        user: session?.user ?? null,
        isAuthenticated: session !== null,
        signIn,
        signOut,
      }}
    >
      {children}
    </AuthContext.Provider>
  )
}
