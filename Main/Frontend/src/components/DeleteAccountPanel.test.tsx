import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeAll, describe, expect, it } from 'vitest'
import { stubApi } from '../test/api-stub'
import { renderSignedIn, stubDialogs } from '../test/render-signed-in'
import { accountNoticeKey } from './account-notice'
import { DeleteAccountPanel } from './DeleteAccountPanel'

let stub: ReturnType<typeof stubApi> | undefined

beforeAll(stubDialogs)
afterEach(() => {
  cleanup()
  stub?.restore()
  sessionStorage.clear()
})

describe('deleting an account', () => {
  it('lists the duties to hand over and offers no way to delete yet', async () => {
    stub = stubApi(() => ({ data: { graceDays: 30, blockers: [
      { code: 'organization_owner', message: 'Transfer ownership of Acme first.', organizationName: 'Acme', complaintReferences: [] },
      { code: 'open_complaints', message: 'Reassign your open complaints in Beta.', organizationName: 'Beta', complaintReferences: ['CMP-1', 'CMP-2'] },
    ] } }))
    renderSignedIn(<DeleteAccountPanel />)

    const list = await screen.findByRole('list', { name: 'Duties to hand over' })
    expect(within(list).getByText('Transfer ownership of Acme first.')).toBeInTheDocument()
    expect(within(list).getByText('CMP-1, CMP-2')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Delete my account' })).not.toBeInTheDocument()
  })

  it('needs the password and a confirmation, then signs out with an explanation', async () => {
    stub = stubApi((request) => request.method === 'get'
      ? { data: { graceDays: 30, blockers: [] } }
      : { data: { message: 'Your account will be deleted. Sign in to cancel.', cancelBy: '2027-01-07T00:00:00Z' } })
    const auth = renderSignedIn(<DeleteAccountPanel />)

    const button = await screen.findByRole('button', { name: 'Delete my account' })
    expect(button).toBeDisabled()
    await userEvent.type(screen.getByLabelText('Password to confirm deletion'), 'Right-pass1')
    await userEvent.click(button)

    const dialog = await screen.findByRole('dialog', { name: 'Delete your account?' })
    expect(stub.calls).toHaveLength(1)
    await userEvent.click(within(dialog).getByRole('button', { name: 'Delete my account' }))

    await waitFor(() => expect(auth.signOut).toHaveBeenCalled())
    expect(stub.calls.at(-1)).toMatchObject({ url: '/me/deletion', body: { currentPassword: 'Right-pass1' } })
    expect(sessionStorage.getItem(accountNoticeKey)).toBe('Your account will be deleted. Sign in to cancel.')
  })

  it('stays signed in and explains a refusal', async () => {
    stub = stubApi((request) => request.method === 'get'
      ? { data: { graceDays: 30, blockers: [] } }
      : { status: 400, data: { message: 'That password is not correct.' } })
    const auth = renderSignedIn(<DeleteAccountPanel />)

    await userEvent.type(await screen.findByLabelText('Password to confirm deletion'), 'nope')
    await userEvent.click(screen.getByRole('button', { name: 'Delete my account' }))
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Delete my account' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('That password is not correct.')
    expect(auth.signOut).not.toHaveBeenCalled()
  })
})
