import { cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { stubApi } from '../test/api-stub'
import { renderSignedIn } from '../test/render-signed-in'
import { ChecklistSettingsPanel, FirstUseChecklist } from './FirstUseChecklist'

let stub: ReturnType<typeof stubApi> | undefined

afterEach(() => {
  cleanup()
  stub?.restore()
})

const handlerList = (dismissed = false, queueDone = false) => ({
  role: 'handler', title: 'Getting started as a handler', dismissed, steps: [
    { key: 'open-queue', title: 'Open your queue', help: 'See what is assigned to you.', done: queueDone, manual: true },
    { key: 'reply', title: 'Reply to a complaint', help: 'Send one reply.', done: true, manual: false },
  ],
})

describe('first-use checklist', () => {
  it('shows progress, lets only manual steps be ticked and saves them on the server', async () => {
    let done = false
    stub = stubApi((request) => {
      if (request.method === 'get') return { data: [handlerList(false, done)] }
      done = true
      return { status: 204 }
    })
    renderSignedIn(<FirstUseChecklist />)

    expect(await screen.findByText('1 of 2 done')).toBeInTheDocument()
    expect(screen.getAllByRole('checkbox')).toHaveLength(1)
    expect(screen.getByRole('link', { name: 'Open your queue' })).toHaveAttribute('href', '/complaints')
    await userEvent.click(screen.getByRole('checkbox', { name: 'Mark "Open your queue" as done' }))

    expect(await screen.findByText('2 of 2 done')).toBeInTheDocument()
    expect(stub.calls.find((call) => call.url === '/me/checklist/handler/steps/open-queue')?.body).toEqual({ done: true })
  })

  it('can be hidden', async () => {
    let dismissed = false
    stub = stubApi((request) => {
      if (request.method === 'get') return { data: [handlerList(dismissed)] }
      dismissed = true
      return { status: 204 }
    })
    renderSignedIn(<FirstUseChecklist />)

    await userEvent.click(await screen.findByRole('button', { name: 'Hide Getting started as a handler' }))

    await waitFor(() => expect(screen.queryByText('Getting started as a handler')).not.toBeInTheDocument())
    expect(stub.calls.map((call) => call.url)).toContain('/me/checklist/handler/dismiss')
  })

  it('points a platform administrator at the administration pages', async () => {
    stub = stubApi(() => ({ data: [{ role: 'platform-admin', title: 'Platform', dismissed: false, steps: [
      { key: 'backup-codes', title: 'Save backup codes', help: 'Keep them safe.', done: false, manual: false },
    ] }] }))
    renderSignedIn(<FirstUseChecklist />, { isPlatformAdmin: true })

    expect(await screen.findByRole('link', { name: 'Save backup codes' })).toHaveAttribute('href', '/admin/account')
  })

  it('leaves the page alone when it cannot be loaded', async () => {
    stub = stubApi(() => ({ status: 500 }))
    renderSignedIn(<FirstUseChecklist />)

    await waitFor(() => expect(stub!.calls).toHaveLength(1))
    expect(screen.queryByRole('heading')).not.toBeInTheDocument()
  })

  it('can be brought back from account settings', async () => {
    stub = stubApi((request) => request.method === 'get' ? { data: [handlerList(true)] } : { status: 204 })
    renderSignedIn(<ChecklistSettingsPanel />)

    await userEvent.click(await screen.findByRole('button', { name: 'Show again: Getting started as a handler, from the start' }))

    await waitFor(() => expect(stub!.calls.map((call) => call.url)).toContain('/me/checklist/handler/replay'))
  })
})
