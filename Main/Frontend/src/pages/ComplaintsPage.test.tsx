import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { describe, expect, it, vi } from 'vitest'
import ComplaintsPage from './ComplaintsPage'

vi.mock('../stores/organizations/useActiveOrganization', () => ({
  useActiveOrganization: () => ({
    activeOrganization: { id: 1, name: 'Test Organization', role: 'Owner' },
  }),
}))

vi.mock('../hooks/useWorkspace', () => ({
  useReportFilters: () => ({ data: undefined }),
  useWorkQueue: () => ({
    data: { items: [{
      id: 42,
      subject: 'Noisy streetlights',
      status: 'Active',
      priority: 'High',
      assignedTo: 'Jane Handler',
      submittedAt: '2026-11-22T10:00:00Z',
      publicReference: 'CMP-TEST42',
    }], page: 1, hasMore: false, statuses: ['Active'] },
    isPending: false,
    isError: false,
    isFetching: false,
    refetch: vi.fn(),
  }),
}))

describe('ComplaintsPage', () => {
  it('renders a complaint and links to its detail page', () => {
    const queryClient = new QueryClient()

    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter>
          <ComplaintsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    )

    const link = screen.getByRole('link', { name: 'Noisy streetlights' })
    expect(link).toHaveAttribute('href', '/complaints/42')
    expect(screen.getByText('CMP-TEST42')).toBeInTheDocument()
  })
})
