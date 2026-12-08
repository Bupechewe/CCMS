import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it } from 'vitest'
import { stubApi } from '../test/api-stub'
import RecoverAccountPage from './RecoverAccountPage'

let stub: ReturnType<typeof stubApi> | undefined

afterEach(() => {
  cleanup()
  stub?.restore()
})

const details = { email: 'old@example.invalid', backupCode: 'ABCDE-FGHJK', newEmail: 'new@example.invalid' }

async function startRecovery() {
  render(<MemoryRouter><RecoverAccountPage /></MemoryRouter>)
  await userEvent.type(screen.getByLabelText('Email address on the account'), details.email)
  await userEvent.type(screen.getByLabelText('Backup code'), details.backupCode)
  await userEvent.type(screen.getByLabelText('New email address'), details.newEmail)
  await userEvent.click(screen.getByRole('button', { name: 'Send code to new email' }))
  await screen.findByText('Step 2 of 2')
}

async function finish(code: string, password: string, confirmation = password) {
  await userEvent.type(screen.getByLabelText('6-digit code'), code)
  await userEvent.type(screen.getByLabelText('New password'), password)
  await userEvent.type(screen.getByLabelText('Confirm new password'), confirmation)
  await userEvent.click(screen.getByRole('button', { name: 'Recover account' }))
}

describe('account recovery with a backup code', () => {
  it('confirms the new address and then sets the new password', async () => {
    stub = stubApi(() => ({ data: { message: 'If the details are correct, a code was sent.' } }))
    await startRecovery()
    await finish('123 456', 'Fresh-pass1')

    expect(await screen.findByText('Account recovered')).toBeInTheDocument()
    expect(stub.calls.map((call) => [call.url, call.body])).toEqual([
      ['/auth/recover/start', details],
      ['/auth/recover/complete', { ...details, emailCode: '123456', newPassword: 'Fresh-pass1', confirmPassword: 'Fresh-pass1' }],
    ])
  })

  it('checks the new password before sending anything', async () => {
    stub = stubApi(() => ({ data: { message: 'Sent.' } }))
    await startRecovery()
    await finish('123456', 'short', 'short')

    expect(await screen.findByText('Use at least 8 characters.')).toBeInTheDocument()
    expect(stub.calls).toHaveLength(1)
  })

  it('stays on the step and explains a refusal', async () => {
    stub = stubApi((request) => request.url === '/auth/recover/start'
      ? { data: { message: 'Sent.' } }
      : { status: 400, data: { code: 'recovery_failed', message: 'Those details could not be confirmed.' } })
    await startRecovery()
    await finish('000000', 'Fresh-pass1')

    expect(await screen.findByRole('alert')).toHaveTextContent('Those details could not be confirmed.')
    expect(screen.getByText('Step 2 of 2')).toBeInTheDocument()
  })
})
