import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it } from 'vitest'
import { stubApi } from '../test/api-stub'
import { AuthProvider } from '../stores/auth/AuthContext'
import LoginPage from './LoginPage'

let stub: ReturnType<typeof stubApi> | undefined

afterEach(() => {
  cleanup()
  stub?.restore()
  localStorage.clear()
})

async function signIn(status: number, data: unknown) {
  stub = stubApi(() => ({ status, data }))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <AuthProvider><MemoryRouter><LoginPage /></MemoryRouter></AuthProvider>
    </QueryClientProvider>,
  )
  await userEvent.type(screen.getByLabelText('Email address'), 'chanda@example.invalid')
  await userEvent.type(screen.getByLabelText('Password'), 'Wrong-pass1')
  await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))
}

describe('sign-in refusals', () => {
  it('says how long a locked account stays locked', async () => {
    await signIn(423, { code: 'account_locked', message: 'This account is temporarily locked. Try again in 5 minute(s).' })
    expect(await screen.findByRole('alert')).toHaveTextContent('Try again in 5 minute(s).')
  })

  it('says that a suspended account is suspended', async () => {
    await signIn(403, { code: 'account_suspended', message: 'This account is suspended.' })
    expect(await screen.findByRole('alert')).toHaveTextContent('This account is suspended.')
  })

  it('gives the same message for a wrong password whatever the server adds', async () => {
    await signIn(401, { code: 'invalid_credentials', message: 'Something else' })
    expect(await screen.findByRole('alert')).toHaveTextContent('Incorrect email or password.')
  })

  it('offers account recovery with a backup code', async () => {
    await signIn(401, {})
    expect(screen.getByRole('link', { name: 'Recover with a backup code' })).toHaveAttribute('href', '/recover')
  })
})
