import { useQuery } from '@tanstack/react-query'
import { getPriorityOptions } from '../api/organization-profile'

export function priorityOptionsKey(organizationId: number | undefined) {
  return ['organization', organizationId, 'priority-options'] as const
}

export function usePriorityOptions(organizationId: number | undefined) {
  return useQuery({
    queryKey: priorityOptionsKey(organizationId),
    queryFn: ({ signal }) => getPriorityOptions(organizationId!, signal),
    enabled: organizationId !== undefined,
    staleTime: 60_000,
    retry: false,
  })
}
