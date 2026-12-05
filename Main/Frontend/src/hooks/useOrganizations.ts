import { useQuery } from '@tanstack/react-query'
import { getOrganizations } from '../api/auth'
import { useAuth } from '../stores/auth/useAuth'

export function useOrganizations() {
  const { isAuthenticated } = useAuth()

  return useQuery({
    queryKey: ['organizations'],
    queryFn: getOrganizations,
    enabled: isAuthenticated,
    staleTime: 60_000,
    retry: false,
  })
}
