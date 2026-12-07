import { useQuery } from '@tanstack/react-query'
import { getComplaintDetail } from '../api/complaints'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export function useComplaintDetail(complaintId: number | null) {
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id

  return useQuery({
    queryKey: ['complaint', organizationId, complaintId],
    queryFn: () => getComplaintDetail(organizationId!, complaintId!),
    enabled: organizationId !== undefined && complaintId !== null,
    staleTime: 30_000,
    retry: false,
  })
}
