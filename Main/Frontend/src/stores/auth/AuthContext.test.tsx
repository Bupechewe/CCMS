import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { apiClient, setAccessToken } from '../../api/client'
import { sessionReply, stubApi } from '../../test/api-stub'
import { AuthProvider } from './AuthContext'
import { useAuth } from './useAuth'

function Probe() {
  const { user } = useAuth()
  return <p>{user ? `Signed in as ${user.fullName}` : 'Signed out'}</p>
}

const open = () => render(
  <QueryClientProvider client={new QueryClient()}>
    <AuthProvider><Probe /></AuthProvider>
  </QueryClientProvider>,
)

let stub: ReturnType<typeof stubApi> | undefined

afterEach(() => {
  cleanup()
  stub?.restore()
  setAccessToken(null)
  localStorage.clear()
  sessionStorage.clear()
})

describe('session restore', () => {
  it('does not call the server when this browser never signed in', () => {
    stub = stubApi(() => ({ status: 500 }))
    open()
    expect(screen.getByText('Signed out')).toBeInTheDocument()
    expect(stub.calls).toHaveLength(0)
  })

  it('restores the session after a reload without showing the signed-out view first', async () => {
    localStorage.setItem('ccms.signedIn', '1')
    stub = stubApi(() => ({ data: sessionReply() }))
    open()
    expect(screen.getByRole('status')).toHaveTextContent('Restoring your session')
    expect(screen.queryByText('Signed out')).not.toBeInTheDocument()

    expect(await screen.findByText('Signed in as Chanda Mwale')).toBeInTheDocument()
    expect(stub.calls.map((call) => call.url)).toEqual(['/auth/refresh'])
    expect(stub.calls[0].headers.get('X-CCMS-Session')).toBe('1')
    // Nothing that could be replayed is kept in browser storage.
    expect(JSON.stringify({ ...localStorage, ...sessionStorage })).not.toContain('access-1')
  })

  it('signs out cleanly when the server says the session is over', async () => {
    localStorage.setItem('ccms.signedIn', '1')
    stub = stubApi(() => ({ status: 401, data: { code: 'session_ended' } }))
    open()
    expect(await screen.findByText('Signed out')).toBeInTheDocument()
    expect(localStorage.getItem('ccms.signedIn')).toBeNull()
    expect(sessionStorage.getItem('ccms.sessionExpired')).toBe('1')
  })

  it('keeps the session and offers a retry when the server cannot be reached', async () => {
    localStorage.setItem('ccms.signedIn', '1')
    let offline = true
    stub = stubApi(() => offline ? { networkError: true } : { data: sessionReply() })
    open()
    expect(await screen.findByRole('alert')).toHaveTextContent('You have not been signed out')
    expect(localStorage.getItem('ccms.signedIn')).toBe('1')

    offline = false
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByText('Signed in as Chanda Mwale')).toBeInTheDocument()
  })

  it('renews an expired token once and repeats the requests that were refused', async () => {
    localStorage.setItem('ccms.signedIn', '1')
    let refreshes = 0
    stub = stubApi((request) => {
      if (request.url === '/auth/refresh') return { data: sessionReply(`access-${++refreshes}`) }
      return request.headers.get('Authorization') === 'Bearer access-1' ? { status: 401 } : { data: 'answer' }
    })
    open()
    await screen.findByText('Signed in as Chanda Mwale')

    const results = await Promise.all([apiClient.get('/one'), apiClient.get('/two')])
    expect(results.map((result) => result.data)).toEqual(['answer', 'answer'])
    expect(refreshes).toBe(2)
    expect(screen.getByText('Signed in as Chanda Mwale')).toBeInTheDocument()
  })

  it('signs out when a refused request cannot be renewed', async () => {
    localStorage.setItem('ccms.signedIn', '1')
    let refreshes = 0
    stub = stubApi((request) => {
      if (request.url === '/auth/refresh') return ++refreshes === 1 ? { data: sessionReply() } : { status: 401 }
      return { status: 401 }
    })
    open()
    await screen.findByText('Signed in as Chanda Mwale')

    await expect(apiClient.get('/one')).rejects.toThrow()
    expect(await screen.findByText('Signed out')).toBeInTheDocument()
  })
})
