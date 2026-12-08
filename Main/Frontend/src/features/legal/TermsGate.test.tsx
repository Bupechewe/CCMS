import { cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeAll, describe, expect, it } from 'vitest'
import { stubApi } from '../../test/api-stub'
import { renderSignedIn, stubDialogs } from '../../test/render-signed-in'
import TermsGate from './TermsGate'

let stub: ReturnType<typeof stubApi> | undefined

beforeAll(stubDialogs)
afterEach(() => {
  cleanup()
  stub?.restore()
})

const terms = (version: number) => ({
  kind: 'terms', versionKey: `platform:${version}`, version, body: `## Using CCMS\n\nWording number ${version}.`,
  isDraft: true, confirmedOn: null, organizationName: null, suspensionNotice: 'Data may be kept longer.',
})

describe('updated terms', () => {
  it('records the version on screen only after the box is ticked', async () => {
    stub = stubApi((request) => request.method === 'get' ? { data: [terms(2)] } : { status: 204 })
    const auth = renderSignedIn(<TermsGate />)

    expect(await screen.findByText('Wording number 2.')).toBeInTheDocument()
    const dialog = screen.getByRole('dialog', { name: 'The terms have changed' })
    const accept = screen.getByRole('button', { name: 'Accept and continue' })
    expect(accept).toBeDisabled()

    // Escape must not get anybody past the terms.
    const cancel = new Event('cancel', { cancelable: true })
    dialog.dispatchEvent(cancel)
    expect(cancel.defaultPrevented).toBe(true)

    await userEvent.click(screen.getByRole('checkbox', { name: 'I have read and agree to these terms.' }))
    await userEvent.click(accept)

    await waitFor(() => expect(auth.updateUser).toHaveBeenCalledWith({ termsAcceptanceRequired: false }))
    expect(stub.calls.at(-1)).toMatchObject({ url: '/me/terms/accept', body: { versionKeys: ['platform:2'] } })
  })

  it('shows the newer text and asks again when it changed meanwhile', async () => {
    let version = 2
    stub = stubApi((request) => {
      if (request.method === 'get') return { data: [terms(version)] }
      version = 3
      return { status: 409, data: { code: 'terms_changed', message: 'The terms changed. Read them again.' } }
    })
    const auth = renderSignedIn(<TermsGate />)

    await userEvent.click(await screen.findByRole('checkbox'))
    await userEvent.click(screen.getByRole('button', { name: 'Accept and continue' }))

    expect(await screen.findByText('Wording number 3.')).toBeInTheDocument()
    expect(screen.getByRole('checkbox')).not.toBeChecked()
    expect(screen.getByRole('alert')).toHaveTextContent('Read them again.')
    expect(auth.updateUser).not.toHaveBeenCalled()
  })

  it('offers signing out instead, after confirming', async () => {
    stub = stubApi((request) => request.method === 'get' ? { data: [terms(2)] } : { status: 204 })
    const auth = renderSignedIn(<TermsGate />)

    await userEvent.click(await screen.findByRole('button', { name: 'Sign out' }))
    expect(auth.signOut).not.toHaveBeenCalled()
    const buttons = await screen.findAllByRole('button', { name: 'Sign out' })
    await userEvent.click(buttons[buttons.length - 1])

    await waitFor(() => expect(auth.signOut).toHaveBeenCalled())
    expect(stub.calls.map((call) => call.url)).toContain('/me/sessions/revoke')
  })
})
