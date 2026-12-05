import { createContext } from 'react'
import type { AuthenticatedUser, LoginResponse } from '../../api/auth'

export interface AuthState {
  user: AuthenticatedUser | null
  isAuthenticated: boolean
  signIn: (response: LoginResponse) => void
  signOut: () => void
}

export const AuthContext = createContext<AuthState | undefined>(undefined)
