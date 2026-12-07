import { apiClient } from './client'

export interface CaseActivity {
  eventType: string
  source: string
  sourceId: number
  occurredAt: string
  actorName: string | null
  detail: string | null
  previous: string | null
  current: string | null
  resolutionSummary: string | null
  visibility: 'Internal' | 'Public' | null
}

interface CaseActivityPage {
  items: CaseActivity[]
  nextCursor: string | null
}

interface CaseSlaCycle {
  id: number
  cycleNumber: number
  responseDueAt: string
  resolutionDueAt: string
  firstResponseAt: string | null
  resolvedAt: string | null
  responseOverdue: boolean
  resolutionOverdue: boolean
  isCurrent: boolean
}

interface CaseSla {
  hasSla: boolean
  cycles: CaseSlaCycle[]
}

export async function getCaseActivity(organizationId: number, complaintId: number, signal: AbortSignal, cursor?: string) {
  const response = await apiClient.get<CaseActivityPage>(
    `/organizations/${organizationId}/complaints/${complaintId}/activity`,
    { params: { cursor, limit: 20 }, signal },
  )
  return response.data
}

export async function getCaseSla(organizationId: number, complaintId: number, signal: AbortSignal) {
  const response = await apiClient.get<CaseSla>(
    `/organizations/${organizationId}/complaints/${complaintId}/sla`, { signal },
  )
  return response.data
}
