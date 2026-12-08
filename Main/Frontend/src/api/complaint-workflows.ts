import { apiClient } from './client'
import { withRetryKey } from './retry-key'
import type { PriorityLevel } from './organization-profile'

export interface ComplaintMessage {
  id: number
  messageType: 'PublicReply' | 'InternalNote' | 'ComplainantResponse'
  body: string
  createdAt: string
  author: string | null
}

export interface ComplaintMember {
  membershipId: number
  userId: number
  fullName: string
  email: string
  role: string
  isActive: boolean
}

export interface LifecycleHistoryEntry {
  id: number
  eventType: string
  reason: string | null
  resolutionSummary: string | null
  fromState: string | null
  toState: string
  actor: string | null
  occurredAt: string
}

export interface PriorityHistoryEntry {
  id: number
  previousPriority: string
  newPriority: string
  changedBy: string | null
  reason: string | null
  occurredAt: string
}

export async function getComplaintMessages(
  organizationId: number,
  complaintId: number,
): Promise<ComplaintMessage[]> {
  const response = await apiClient.get<ComplaintMessage[]>(
    `/organizations/${organizationId}/complaints/${complaintId}/messages`,
  )
  return response.data
}

export async function createComplaintMessage(
  organizationId: number,
  complaintId: number,
  body: string,
  messageType: 'PublicReply' | 'InternalNote' | 'ComplainantResponse',
): Promise<ComplaintMessage> {
  const response = await withRetryKey(['message', organizationId, complaintId, messageType, body], (retry) =>
    apiClient.post<ComplaintMessage>(
      `/organizations/${organizationId}/complaints/${complaintId}/messages`,
      { body, messageType },
      { headers: retry },
    ))
  return response.data
}

export async function updateComplaintPriority(
  organizationId: number,
  complaintId: number,
  priority: PriorityLevel,
  reason?: string,
): Promise<unknown> {
  const response = await apiClient.patch(
    `/organizations/${organizationId}/complaints/${complaintId}/priority`,
    { priority, reason },
  )
  return response.data
}

export async function updateComplaintStatus(
  organizationId: number,
  complaintId: number,
  targetStateId: number,
  reason?: string,
  resolutionSummary?: string,
): Promise<unknown> {
  const response = await apiClient.patch(
    `/organizations/${organizationId}/complaints/${complaintId}/status`,
    { targetStateId, reason, resolutionSummary },
  )
  return response.data
}

export async function getLifecycleHistory(
  organizationId: number,
  complaintId: number,
): Promise<LifecycleHistoryEntry[]> {
  const response = await apiClient.get<LifecycleHistoryEntry[]>(
    `/organizations/${organizationId}/complaints/${complaintId}/lifecycle-history`,
  )
  return response.data
}

export async function getPriorityHistory(
  organizationId: number,
  complaintId: number,
): Promise<PriorityHistoryEntry[]> {
  const response = await apiClient.get<PriorityHistoryEntry[]>(
    `/organizations/${organizationId}/complaints/${complaintId}/priority-history`,
  )
  return response.data
}

export async function getOrganizationMembers(
  organizationId: number,
): Promise<ComplaintMember[]> {
  const response = await apiClient.get<ComplaintMember[]>(
    `/organizations/${organizationId}/members`,
  )
  return response.data
}

export async function updateComplaintAssignment(
  organizationId: number,
  complaintId: number,
  assignedToUserId: number | null,
  reason?: string,
): Promise<unknown> {
  const response = await apiClient.patch(
    `/organizations/${organizationId}/complaints/${complaintId}/assignment`,
    { assignedToUserId, reason },
  )
  return response.data
}
