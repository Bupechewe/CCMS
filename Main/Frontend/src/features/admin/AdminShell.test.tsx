import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { stubApi } from '../../test/api-stub'
import { renderSignedIn, stubDialogs } from '../../test/render-signed-in'
import AdminShell from './AdminShell'

let stub: ReturnType<typeof stubApi>

const overview = { totalAccounts: 12, activeAccounts: 9, suspendedAccounts: 2, totalOrganizations: 4, suspendedOrganizations: 1, platformAdministrators: 2 }
const health = {
  checks: [{ name: 'database', status: 'Healthy' }],
  email: { deliveryEnabled: true, pending: 0, failed: 0, oldestPendingAt: null },
  jobs: [{ name: 'AnonymousCleanup', enabled: true, lastRunAt: null, lastRunSucceeded: null }],
}

beforeEach(() => {
  stubDialogs()
  stub = stubApi((request) => {
    const url = request.url ?? ''
    if (url.includes('/admin/overview')) return { data: overview }
    if (url.includes('/admin/health')) return { data: health }
    if (url.includes('/admin/audit')) return { data: { items: [], page: 1, pageSize: 10, total: 0 } }
    return { data: [] }
  })
})
afterEach(() => { cleanup(); stub.restore() })

const open = (route = '/admin/overview') =>
  renderSignedIn(<AdminShell />, { fullName: 'Chanda Mwale', isPlatformAdmin: true }, route)

describe('admin side panel', () => {
  it('lists every section with the title, the person and Sign out', async () => {
    open()
    const nav = screen.getByRole('navigation', { name: 'Administration sections' })
    expect(within(nav).getAllByRole('link').map((link) => link.textContent)).toEqual(
      ['Overview', 'Accounts', 'Organizations', 'Administrators', 'Audit', 'Health', 'My account'])
    expect(screen.getByText('CCMS platform administration')).toBeInTheDocument()
    const panel = document.getElementById('admin-navigation')!
    expect(within(panel).getByText('Chanda Mwale')).toBeInTheDocument()
    expect(within(panel).getByText('Platform administrator')).toBeInTheDocument()
    expect(within(panel).getByRole('button', { name: 'Sign out' })).toBeInTheDocument()
    expect(await screen.findByText('Total accounts')).toBeInTheDocument()
  })

  it('marks the current section with a tinted background and bold label, not a strip', async () => {
    open('/admin/accounts')
    const nav = screen.getByRole('navigation', { name: 'Administration sections' })
    const active = within(nav).getByRole('link', { name: 'Accounts' })
    expect(active).toHaveAttribute('aria-current', 'page')
    expect(active.className).toMatch(/bg-tint/)
    expect(active.className).toMatch(/font-bold/)
    expect(active.className).not.toMatch(/border-l|border-s|border-r/)
    expect(within(nav).getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
    await waitFor(() => expect(screen.getByRole('heading', { level: 1 })).toBeInTheDocument())
  })

  it('opens "/admin" on the overview', async () => {
    open('/admin')
    expect(await screen.findByRole('heading', { name: 'Overview' })).toBeInTheDocument()
    expect(within(screen.getByRole('navigation', { name: 'Administration sections' })).getByRole('link', { name: 'Overview' }))
      .toHaveAttribute('aria-current', 'page')
  })
})

describe('admin phone drawer', () => {
  const panel = () => document.getElementById('admin-navigation')!

  it('is hidden from keyboard and screen readers while closed', () => {
    open()
    expect(panel().className).toMatch(/\binvisible\b/)
    expect(screen.getByRole('button', { name: 'Open navigation' })).toHaveAttribute('aria-expanded', 'false')
    expect(document.querySelector('button[aria-label="Close navigation"]')).toHaveAttribute('tabindex', '-1')
    // The phone-only buttons hide at desktop width through utilities that outrank the component styles.
    expect(screen.getByRole('button', { name: 'Open navigation' }).className).toMatch(/lg:hidden/)
    expect(panel().querySelector('button[aria-label="Close menu"]')!.className).toMatch(/lg:hidden/)
  })

  it('opens with focus inside, then closes on Escape and returns focus to the menu button', async () => {
    open()
    const menuButton = screen.getByRole('button', { name: 'Open navigation' })
    await userEvent.click(menuButton)
    expect(panel().className).not.toMatch(/\binvisible\b/)
    expect(panel().className).toMatch(/translate-x-0/)
    expect(menuButton).toHaveAttribute('aria-expanded', 'true')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Close menu' })).toHaveFocus())

    await userEvent.keyboard('{Escape}')
    expect(panel().className).toMatch(/\binvisible\b/)
    await waitFor(() => expect(menuButton).toHaveFocus())
  })

  it('keeps Tab inside the open drawer', async () => {
    open()
    await userEvent.click(screen.getByRole('button', { name: 'Open navigation' }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Close menu' })).toHaveFocus())
    await userEvent.keyboard('{Shift>}{Tab}{/Shift}')
    expect(within(panel()).getByRole('button', { name: 'Sign out' })).toHaveFocus()
    await userEvent.keyboard('{Tab}')
    expect(screen.getByRole('button', { name: 'Close menu' })).toHaveFocus()
  })

  it('closes on a click of the backdrop and after choosing an item', async () => {
    open()
    const menuButton = screen.getByRole('button', { name: 'Open navigation' })
    await userEvent.click(menuButton)
    await userEvent.click(document.querySelector('button[aria-label="Close navigation"]')!)
    expect(panel().className).toMatch(/\binvisible\b/)
    await waitFor(() => expect(menuButton).toHaveFocus())

    await userEvent.click(menuButton)
    await userEvent.click(within(panel()).getByRole('link', { name: 'Accounts' }))
    expect(panel().className).toMatch(/\binvisible\b/)
    await waitFor(() => expect(menuButton).toHaveFocus())
  })
})
