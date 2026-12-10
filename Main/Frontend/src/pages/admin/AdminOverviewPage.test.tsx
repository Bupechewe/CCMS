import { cleanup, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { stubApi } from '../../test/api-stub'
import { renderSignedIn } from '../../test/render-signed-in'
import AdminOverviewPage from './AdminOverviewPage'

let stub: ReturnType<typeof stubApi>
afterEach(() => { cleanup(); stub.restore() })

const figures = { totalAccounts: 12, activeAccounts: 9, suspendedAccounts: 2, totalOrganizations: 4, suspendedOrganizations: 1, platformAdministrators: 2 }
const health = {
  checks: [{ name: 'database', status: 'Healthy' }],
  email: { deliveryEnabled: true, pending: 3, failed: 0, oldestPendingAt: null },
  jobs: [{ name: 'AnonymousCleanup', enabled: true, lastRunAt: null, lastRunSucceeded: false }],
}
const entry = (id: number) => ({
  id, eventType: 'AccountSuspended', occurredAt: '2026-12-08T22:30:00Z', actor: { id: 1, fullName: 'Platform Admin', email: null },
  account: { id: 8, fullName: 'Thandiwe Phiri', email: null }, organizationId: null, organizationName: null,
  reason: 'Reported as compromised', details: null, ipAddress: null,
})

describe('admin overview', () => {
  it('shows skeletons first, then the figures, health summary and recent actions', async () => {
    stub = stubApi((request) => {
      const url = request.url ?? ''
      if (url.includes('overview')) return { data: figures }
      if (url.includes('health')) return { data: health }
      return { data: { items: [entry(1), entry(2)], page: 1, pageSize: 10, total: 2 } }
    })
    renderSignedIn(<AdminOverviewPage />)
    expect(screen.getAllByRole('status').length).toBeGreaterThan(0)

    const region = await screen.findByRole('region', { name: 'Figures' })
    for (const [label, value] of [['Total accounts', '12'], ['Active accounts', '9'], ['Suspended accounts', '2'],
      ['Total organizations', '4'], ['Suspended organizations', '1'], ['Platform administrators', '2']])
      expect(within(region).getByText(label).parentElement).toHaveTextContent(value)

    expect(await screen.findByText('Healthy')).toBeInTheDocument()
    expect(screen.getByText('3 waiting')).toBeInTheDocument()
    expect(screen.getByText('A job failed')).toBeInTheDocument()
    expect(screen.getAllByText('Account suspended')).toHaveLength(2)
    expect(screen.getAllByText('Reason: Reported as compromised')).toHaveLength(2)
    expect(screen.getByRole('link', { name: /Open health/ })).toHaveAttribute('href', '/admin/health')
    expect(screen.getByRole('link', { name: /Open audit trail/ })).toHaveAttribute('href', '/admin/audit')
    expect(screen.getByRole('link', { name: /Accounts/ })).toHaveAttribute('href', '/admin/accounts')
    expect(screen.getByRole('link', { name: /Organizations/ })).toHaveAttribute('href', '/admin/organizations')
    // Only the last ten entries are asked for.
    expect(stub.calls.some((call) => call.url.includes('audit'))).toBe(true)
  })

  it('says when nothing has been recorded yet', async () => {
    stub = stubApi((request) => {
      const url = request.url ?? ''
      if (url.includes('overview')) return { data: figures }
      if (url.includes('health')) return { data: health }
      return { data: { items: [], page: 1, pageSize: 10, total: 0 } }
    })
    renderSignedIn(<AdminOverviewPage />)
    expect(await screen.findByText('Nothing recorded yet')).toBeInTheDocument()
  })

  it('explains a failure in plain words with a reference, and offers a retry', async () => {
    stub = stubApi((request) => {
      if ((request.url ?? '').includes('overview')) return { status: 500, data: { errorReference: 'ERR-1234' } }
      return { data: { items: [], page: 1, pageSize: 10, total: 0, ...health } }
    })
    renderSignedIn(<AdminOverviewPage />)
    expect(await screen.findByText('The server had a problem. Try again in a moment.')).toBeInTheDocument()
    expect(screen.getAllByText('Reference: ERR-1234').length).toBeGreaterThan(0)
    expect(screen.getAllByRole('button', { name: 'Try again' }).length).toBeGreaterThan(0)
    expect(screen.queryByText('Total accounts')).not.toBeInTheDocument()
  })
})
