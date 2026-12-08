import { cleanup, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { getUnreadCount } from '../api/notifications'
import { AuthContext } from '../stores/auth/auth-context'
import NotificationBell from './NotificationBell'

vi.mock('../api/notifications', () => ({ getUnreadCount: vi.fn() }))

function renderBell() {
  const queryClient = new QueryClient()
  render(
    <QueryClientProvider client={queryClient}>
      <AuthContext.Provider value={{
        user: { id: 1, email: 'person@example.invalid', fullName: 'Person' },
        isAuthenticated: true, signIn: vi.fn(), signOut: vi.fn(), updateUser: vi.fn(),
      }}>
        <MemoryRouter><NotificationBell /></MemoryRouter>
      </AuthContext.Provider>
    </QueryClientProvider>,
  )
  return queryClient
}

afterEach(() => {
  cleanup()
  vi.resetAllMocks()
})

describe('NotificationBell', () => {
  it('links to the inbox and shows the unread count', async () => {
    vi.mocked(getUnreadCount).mockResolvedValue(3)
    renderBell()

    const bell = await screen.findByRole('link', { name: 'Notifications, 3 unread' })
    expect(bell).toHaveAttribute('href', '/notifications')
    expect(bell).toHaveTextContent('3')
  })

  it('updates the count when the inbox is refreshed', async () => {
    vi.mocked(getUnreadCount).mockResolvedValueOnce(0).mockResolvedValue(120)
    const queryClient = renderBell()
    expect(await screen.findByRole('link', { name: 'Notifications, 0 unread' })).toHaveTextContent('')

    await queryClient.invalidateQueries({ queryKey: ['notifications'] })

    expect(await screen.findByRole('link', { name: 'Notifications, 120 unread' })).toHaveTextContent('99+')
  })
})
