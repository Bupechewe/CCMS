import type { ReactNode } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { vi } from 'vitest'
import { ConfirmProvider, ToastProvider } from '../components/ui'
import { AuthContext, type AuthState } from '../stores/auth/auth-context'

/** jsdom has no modal dialogs; this is enough for the app's own use of them. */
export function stubDialogs() {
  HTMLDialogElement.prototype.showModal = function showModal() { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function close() { this.removeAttribute('open') }
}

export function renderSignedIn(page: ReactNode, account: Partial<NonNullable<AuthState['user']>> = {}, route = '/') {
  const auth: AuthState = {
    user: { id: 5, fullName: 'Chanda Mwale', email: 'chanda@example.invalid', ...account },
    isAuthenticated: true, signIn: vi.fn(), signOut: vi.fn(), updateUser: vi.fn(),
  }
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <ConfirmProvider><ToastProvider>
        <AuthContext.Provider value={auth}><MemoryRouter initialEntries={[route]}>{page}</MemoryRouter></AuthContext.Provider>
      </ToastProvider></ConfirmProvider>
    </QueryClientProvider>,
  )
  return auth
}
