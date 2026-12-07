import { useQuery } from '@tanstack/react-query'
import { getUnreadCount } from '../api/notifications'

/** Unread notification count for the header bell. Refreshes on page change and every minute. */
export function useUnreadCount(organizationId: number | undefined, pathname: string): number {
  const query = useQuery({
    queryKey: ['organization', organizationId, 'unread-count', pathname === '/notifications' ? 'open' : 'closed'],
    queryFn: () => getUnreadCount(organizationId!),
    enabled: organizationId !== undefined,
    refetchInterval: 60_000,
    retry: false,
  })
  return query.data ?? 0
}
