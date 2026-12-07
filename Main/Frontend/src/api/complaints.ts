import { apiClient } from './client'

export interface ComplaintSummary {
  id: number
  subject: string
  description: string
  status: string
  submittedAt: string
  updatedAt: string | null
  publicReference: string | null
  categoryId: number | null
  departmentId: number | null
  assignedToUserId: number | null
  assignedTo: string | null
  priority: string
  resolvedAt: string | null
  resolvedByUserId: number | null
  resolutionSummary: string | null
  closedAt: string | null
  closedByUserId: number | null
  lastReopenedAt: string | null
  lastReopenedByUserId: number | null
  workflowState: string | null
  lifecycleStage: string | null
}

export interface ComplaintTransition {
  stateId: number
  name: string
  lifecycleStage: 'Active' | 'Resolved' | 'Closed'
  requiresReason: boolean
}

export interface ComplaintDetail extends ComplaintSummary {
  organizationId: number
  submittedByUserId: number | null
  canAssign: boolean
  canChangePriority: boolean
  canTransition: boolean
  canWriteStaffMessages: boolean
  canWriteOwnMessages: boolean
  allowedTransitions: ComplaintTransition[]
}

export async function getComplaintDetail(
  organizationId: number,
  complaintId: number,
): Promise<ComplaintDetail> {
  const response = await apiClient.get<ComplaintDetail>(
    `/organizations/${organizationId}/complaints/${complaintId}`,
  )

  return response.data
}
