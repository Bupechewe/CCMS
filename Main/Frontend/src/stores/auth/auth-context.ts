import { createContext } from 'react'
import type { AuthenticatedUser, LoginResponse } from '../../api/auth'

export interface AuthState {
  user: AuthenticatedUser | null
  isAuthenticated: boolean
  signIn: (response: LoginResponse) => void
  signOut: () => void
  /** Changes what is known about the signed-in account without starting a new session. */
  updateUser: (patch: Partial<AuthenticatedUser>) => void
}

export const AuthContext = createContext<AuthState | undefined>(undefined)
