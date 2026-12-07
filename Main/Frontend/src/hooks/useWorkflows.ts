import { useQuery } from '@tanstack/react-query'
import { getWorkflows } from '../api/workflows'

export function useWorkflows(organizationId: number | undefined) {
  return useQuery({
    queryKey: ['organization', organizationId, 'workflows'],
    queryFn: ({ signal }) => getWorkflows(organizationId!, signal),
    enabled: organizationId !== undefined,
  })
}
