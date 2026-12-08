import { apiClient } from './client'

export const reportFilterKeys = ['from', 'to', 'departmentId', 'categoryId', 'priority', 'status', 'handlerId'] as const
export type ReportFilters = Partial<Record<(typeof reportFilterKeys)[number], string>>

export interface ReportFilterOptions {
  statuses: string[]
  priorities: string[]
  departments: Array<{ id: number; name: string }>
  categories: Array<{ id: number; name: string }>
  handlers: Array<{ id: number; name: string }>
}

export function readReportFilters(params: URLSearchParams): ReportFilters {
  const filters: ReportFilters = {}
  for (const key of reportFilterKeys) {
    const value = params.get(key)
    if (value) filters[key] = value
  }
  return filters
}

export interface ReportSummary {
  organizationId: number
  asOf: string
  from: string
  to: string
  timeZone: string
  definition: string
  totalComplaints: number
  openComplaints: number
  assignedComplaints: number
  unassignedComplaints: number
  everResolvedComplaints: number
  currentlyResolvedComplaints: number
  currentlyClosedComplaints: number
  reopenedComplaints: number
  slaPerformance: {
    totalCycles: number
    firstResponsesRecorded: number
    averageHoursToFirstResponse: number | null
    response: {
      compliancePercent: number | null
      met: number
      breached: number
      pending: number
      endedBeforeDeadline: number
    }
    resolution: {
      compliancePercent: number | null
      met: number
      breached: number
      pending: number
      endedBeforeDeadline: number
    }
  }
  resolutionPerformance: {
    complaintsWithFirstResolution: number
    averageHoursToFirstResolution: number | null
    medianHoursToFirstResolution: number | null
    resolvedTransitionCount: number
    reopenedTransitionCount: number
  }
  dailySubmissionTrend: Array<{ date: string; count: number }>
  handlerWorkload: Array<{
    handlerUserId: number
    handlerName: string
    assignedComplaints: number
    currentlyResolved: number
    currentlyClosed: number
  }>
  byStatus: Array<{ status: string; count: number }>
  byPriority: Array<{ priority: string; count: number }>
  byCategory: Array<{ categoryId: number | null; categoryName: string | null; count: number }>
  byDepartment: Array<{ departmentId: number | null; departmentName: string | null; count: number; openCount: number }>
}

export async function getOrganizationReport(organizationId: number, filters: ReportFilters, signal: AbortSignal) {
  const response = await apiClient.get<ReportSummary>(
    `/organizations/${organizationId}/reports/summary`, { params: filters, signal },
  )
  return response.data
}

export type ReportFormat = 'csv' | 'xlsx' | 'pdf'

export async function downloadOrganizationReport(organizationId: number, format: ReportFormat, filters: ReportFilters) {
  const response = await apiClient.get<Blob>(
    `/organizations/${organizationId}/reports/export`,
    { params: { ...filters, format }, responseType: 'blob', timeout: 60_000 },
  )
  return response.data
}

export async function getReportFilters(organizationId: number, signal: AbortSignal) {
  const response = await apiClient.get<ReportFilterOptions>(
    `/organizations/${organizationId}/reports/filters`, { signal },
  )
  return response.data
}
