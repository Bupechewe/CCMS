import { apiClient } from './client'

/** One entry of the account inbox. Everything but the event name is empty once access is lost. */
export interface AccountNotification {
  id: number
  eventName: string
  available: boolean
  title: string | null
  reference: string | null
  organizationName: string | null
  createdAt: string
  readAt: string | null
}

export interface AccountNotificationList {
  items: AccountNotification[]
  hasMore: boolean
  nextBeforeId: number | null
}

export interface OpenedNotification {
  id: number
  readAt: string
  destination: 'complaint' | 'tracking' | 'unavailable'
  organizationId: number | null
  complaintId: number | null
  reference: string | null
}

export interface NotificationPreferences {
  emailEnabled: boolean
  inAppEnabled: boolean
  updatedAt: string | null
}

/** Account-wide when no organization is given; otherwise the member's choices in that organization. */
const preferencesPath = (organizationId: number | null) => organizationId === null
  ? '/me/notifications/preferences'
  : `/organizations/${organizationId}/notifications/preferences/`

export async function getNotifications(beforeId?: number): Promise<AccountNotificationList> {
  const response = await apiClient.get<AccountNotificationList>('/me/notifications', {
    params: { limit: 20, beforeId },
  })
  return response.data
}

export async function getUnreadCount(): Promise<number> {
  const response = await apiClient.get<{ unreadCount: number }>('/me/notifications/unread-count')
  return response.data.unreadCount ?? 0
}

export async function openNotification(id: number): Promise<OpenedNotification> {
  const response = await apiClient.post<OpenedNotification>(`/me/notifications/${id}/open`)
  return response.data
}

export async function markAllNotificationsRead(): Promise<number> {
  const response = await apiClient.post<{ updated: number }>('/me/notifications/read-all')
  return response.data.updated
}

export async function getNotificationPreferences(organizationId: number | null): Promise<NotificationPreferences> {
  const response = await apiClient.get<NotificationPreferences>(preferencesPath(organizationId))
  return response.data
}

export async function updateNotificationPreferences(
  organizationId: number | null,
  emailEnabled: boolean,
  inAppEnabled: boolean,
): Promise<NotificationPreferences> {
  const response = await apiClient.put<NotificationPreferences>(preferencesPath(organizationId), {
    emailEnabled, inAppEnabled,
  })
  return response.data
}
