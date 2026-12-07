import { render, screen, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { describe, expect, it, vi } from 'vitest'
import OrganizationSettingsPage from './OrganizationSettingsPage'

vi.mock('../stores/organizations/useActiveOrganization', () => ({
  useActiveOrganization: () => ({
    activeOrganization: { id: 7, name: 'Campus Services', role: 'Owner' },
  }),
}))

vi.mock('../stores/auth/useAuth', () => ({
  useAuth: () => ({ user: { id: 1, fullName: 'Olivia Owner', email: 'olivia@example.com' } }),
}))

vi.mock('../api/organization-admin', () => ({
  getSubmissionSettings: vi.fn().mockResolvedValue({
    allowRegisteredSubmissions: true,
    allowGuestSubmissions: false,
  }),
  getOrganizationMembers: vi.fn().mockResolvedValue([
    {
      membershipId: 9,
      userId: 1,
      fullName: 'Olivia Owner',
      email: 'olivia@example.com',
      role: 'Owner',
      isActive: true,
      joinedAt: '2026-11-20T10:00:00Z',
    },
    {
      membershipId: 10,
      userId: 20,
      fullName: 'Alex Handler',
      email: 'alex@example.com',
      role: 'ComplaintHandler',
      isActive: true,
      joinedAt: '2026-11-22T10:00:00Z',
    },
  ]),
  getInvitations: vi.fn().mockResolvedValue([]),
  updateSubmissionSettings: vi.fn(),
  changeMemberRole: vi.fn(),
  deactivateMember: vi.fn(),
  reactivateMember: vi.fn(),
  transferOwnership: vi.fn(),
  createInvitation: vi.fn(),
  revokeInvitation: vi.fn(),
}))

describe('OrganizationSettingsPage', () => {
  it('shows organization settings and a member record', async () => {
    const queryClient = new QueryClient()

    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter>
          <OrganizationSettingsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    )

    expect(await screen.findByRole('heading', { name: 'Campus Services' })).toBeInTheDocument()
    expect(await screen.findByText('Alex Handler')).toBeInTheDocument()
    expect(screen.getByText('Registered submissions')).toBeInTheDocument()

    const ownerRow = within(screen.getByText('Olivia Owner').closest('tr')!)
    expect(ownerRow.getByText('Organization owner (you)')).toBeInTheDocument()
    expect(ownerRow.queryByRole('combobox')).not.toBeInTheDocument()
    expect(ownerRow.queryByRole('button')).not.toBeInTheDocument()

    const handlerRow = within(screen.getByText('Alex Handler').closest('tr')!)
    expect(handlerRow.getByRole('combobox')).toHaveValue('ComplaintHandler')
    expect(handlerRow.getByRole('button', { name: 'Deactivate' })).toBeInTheDocument()
  })
})
