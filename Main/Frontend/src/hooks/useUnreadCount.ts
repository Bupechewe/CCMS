import { useQuery } from '@tanstack/react-query'
import { getUnreadCount } from '../api/notifications'
import { useAuth } from '../stores/auth/useAuth'

/**
 * Unread notifications across the whole account, for the header bell and the inbox.
 * Live updates refresh it; so does moving to another page.
 */
export function useUnreadCount(pathname = ''): number {
  const { user } = useAuth()
  const query = useQuery({
    queryKey: ['notifications', 'unread-count', user?.id, pathname],
    queryFn: getUnreadCount,
    enabled: user !== null,
    placeholderData: (previous) => previous,
    retry: false,
  })
  return query.data ?? 0
}
