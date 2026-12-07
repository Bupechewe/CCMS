import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  createComplaintMessage,
  getComplaintMessages,
  getLifecycleHistory,
  getPriorityHistory,
  updateComplaintAssignment,
  updateComplaintPriority,
  updateComplaintStatus,
} from '../api/complaint-workflows'
import type { PriorityLevel } from '../api/organization-profile'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export function useComplaintMessages(complaintId: number | null) {
  const organizationId = useActiveOrganization().activeOrganization?.id

  return useQuery({
    queryKey: ['complaint-messages', organizationId, complaintId],
    queryFn: () => getComplaintMessages(organizationId!, complaintId!),
    enabled: organizationId !== undefined && complaintId !== null,
  })
}

export function useCreateComplaintMessage(complaintId: number) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  const queryClient = useQueryClient()

  return useMutation({
    mutationFn: ({
      body,
      messageType,
    }: {
      body: string
      messageType: 'PublicReply' | 'InternalNote' | 'ComplainantResponse'
    }) => createComplaintMessage(organizationId!, complaintId, body, messageType),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId] })
      void queryClient.invalidateQueries({ queryKey: ['complaint-messages', organizationId, complaintId] })
      void queryClient.invalidateQueries({ queryKey: ['complaint', organizationId, complaintId] })
    },
  })
}

export function useLifecycleHistory(complaintId: number) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  return useQuery({
    queryKey: ['complaint-lifecycle', organizationId, complaintId],
    queryFn: () => getLifecycleHistory(organizationId!, complaintId),
    enabled: organizationId !== undefined,
  })
}

export function usePriorityHistory(complaintId: number) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  return useQuery({
    queryKey: ['complaint-priority-history', organizationId, complaintId],
    queryFn: () => getPriorityHistory(organizationId!, complaintId),
    enabled: organizationId !== undefined,
  })
}

export function useUpdateComplaintPriority(complaintId: number) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  const queryClient = useQueryClient()

  return useMutation({
    mutationFn: ({ priority, reason }: { priority: PriorityLevel; reason?: string }) =>
      updateComplaintPriority(organizationId!, complaintId, priority, reason),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['complaint', organizationId, complaintId] })
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId] })
      void queryClient.invalidateQueries({ queryKey: ['complaint-priority-history', organizationId, complaintId] })
    },
  })
}

export function useUpdateComplaintStatus(complaintId: number) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  const queryClient = useQueryClient()

  return useMutation({
    mutationFn: ({ targetStateId, reason, resolutionSummary }: { targetStateId: number; reason?: string; resolutionSummary?: string }) =>
      updateComplaintStatus(organizationId!, complaintId, targetStateId, reason, resolutionSummary),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['complaint', organizationId, complaintId] })
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId] })
      void queryClient.invalidateQueries({ queryKey: ['complaint-lifecycle', organizationId, complaintId] })
    },
  })
}

export function useUpdateComplaintAssignment(complaintId: number) {
  const organizationId = useActiveOrganization().activeOrganization?.id
  const queryClient = useQueryClient()

  return useMutation({
    mutationFn: ({ assignedToUserId, reason }: { assignedToUserId: number | null; reason?: string }) =>
      updateComplaintAssignment(organizationId!, complaintId, assignedToUserId, reason),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['complaint', organizationId, complaintId] })
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId] })
    },
  })
}
