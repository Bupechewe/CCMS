import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it } from 'vitest'
import { sessionReply, stubApi } from '../test/api-stub'
import { AuthProvider } from '../stores/auth/AuthContext'
import LoginPage from './LoginPage'

let stub: ReturnType<typeof stubApi> | undefined

afterEach(() => {
  cleanup()
  stub?.restore()
  localStorage.clear()
})

function open() {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <AuthProvider><MemoryRouter><LoginPage /></MemoryRouter></AuthProvider>
    </QueryClientProvider>,
  )
}

async function signIn(status: number, data: unknown) {
  stub = stubApi(() => ({ status, data }))
  open()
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

describe('an account waiting to be deleted', () => {
  it('can be kept by cancelling the deletion with the same details', async () => {
    let cancelled = false
    stub = stubApi((request) => {
      if (request.url === '/auth/cancel-deletion') {
        cancelled = true
        return { data: { message: 'Kept.' } }
      }
      return cancelled
        ? { data: sessionReply() }
        : { status: 403, data: { code: 'deletion_pending', message: 'This account is set to be deleted on 7 January.' } }
    })
    open()
    await userEvent.type(screen.getByLabelText('Email address'), 'chanda@example.invalid')
    await userEvent.type(screen.getByLabelText('Password'), 'Right-pass1')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('set to be deleted on 7 January.')

    await userEvent.click(screen.getByRole('button', { name: 'Cancel deletion and sign in' }))

    await waitFor(() => expect(stub!.calls.map((call) => call.url))
      .toEqual(['/auth/login', '/auth/cancel-deletion', '/auth/login']))
    expect(stub.calls[1].body).toEqual({ email: 'chanda@example.invalid', password: 'Right-pass1' })
  })
})
