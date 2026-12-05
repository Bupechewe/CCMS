import { useQuery } from '@tanstack/react-query'
import { getOrganizationReport, getReportFilters, type ReportFilters } from '../api/organization-reports'
import { getMyComplaints, getWorkQueue, getWorkspace, getWorkspaceActivity, type QueueFilters } from '../api/workspace'
import { useAuth } from '../stores/auth/useAuth'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export function useWorkspace() {
  const organizationId = useActiveOrganization().activeOrganization?.id
  return useQuery({
    queryKey: ['organization', organizationId, 'workspace'],
    queryFn: ({ signal }) => getWorkspace(organizationId!, signal),
    enabled: organizationId !== undefined,
  })
}

export function useWorkQueue(filters: QueueFilters) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  return useQuery({
    queryKey: ['organization', organizationId, 'work-queue', filters],
    queryFn: ({ signal }) => getWorkQueue(organizationId!, filters, signal),
    enabled: organizationId !== undefined,
  })
}

export function useMyComplaints(page = 1, organizationId?: number) {
  const { user } = useAuth()
  return useQuery({
    queryKey: ['my-complaints', user?.id, organizationId, page],
    queryFn: ({ signal }) => getMyComplaints(page, organizationId, signal),
    enabled: user !== null,
  })
}

export function useWorkspaceReport(organizationId: number, filters: ReportFilters) {
  return useQuery({
    queryKey: ['organization', organizationId, 'overview-report', filters],
    queryFn: ({ signal }) => getOrganizationReport(organizationId, filters, signal),
    retry: false,
  })
}

export function useReportFilters(organizationId: number | undefined) {
  return useQuery({
    queryKey: ['organization', organizationId, 'report-filters'],
    queryFn: ({ signal }) => getReportFilters(organizationId!, signal),
    enabled: organizationId !== undefined,
    staleTime: 60_000,
    retry: false,
  })
}

export function useWorkspaceActivity(organizationId: number) {
  return useQuery({
    queryKey: ['organization', organizationId, 'workspace-activity'],
    queryFn: ({ signal }) => getWorkspaceActivity(organizationId, signal),
    retry: false,
  })
}
