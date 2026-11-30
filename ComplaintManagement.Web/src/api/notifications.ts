import { apiClient } from './client'

export interface InAppNotification {
  id: number
  organizationId: number
  complaintId: number | null
  eventType: string
  createdAt: string
  readAt: string | null
}

export interface NotificationList {
  items: InAppNotification[]
  hasMore: boolean
  nextBeforeId: number | null
}

export interface NotificationPreferences {
  organizationId: number
  userId: number
  emailEnabled: boolean
  inAppEnabled: boolean
  updatedAt: string | null
}

export async function getNotifications(
  organizationId: number,
  options: { limit?: number; beforeId?: number; unreadOnly?: boolean } = {},
): Promise<NotificationList> {
  const params = new URLSearchParams()
  if (options.limit) params.set('limit', String(options.limit))
  if (options.beforeId) params.set('beforeId', String(options.beforeId))
  if (options.unreadOnly) params.set('unreadOnly', 'true')
  const suffix = params.size ? `?${params.toString()}` : ''
  const response = await apiClient.get<NotificationList>(
    `/organizations/${organizationId}/notifications${suffix}`,
  )
  return response.data
}

export async function getUnreadCount(organizationId: number): Promise<number> {
  const response = await apiClient.get<{ unreadCount: number }>(
    `/organizations/${organizationId}/notifications/unread-count`,
  )
  return response.data.unreadCount
}

export async function markNotificationRead(
  organizationId: number,
  notificationId: number,
): Promise<{ id: number; readAt: string }> {
  const response = await apiClient.patch<{ id: number; readAt: string }>(
    `/organizations/${organizationId}/notifications/${notificationId}/read`,
  )
  return response.data
}

export async function getNotificationPreferences(
  organizationId: number,
): Promise<NotificationPreferences> {
  const response = await apiClient.get<NotificationPreferences>(
    `/organizations/${organizationId}/notifications/preferences/`,
  )
  return response.data
}

export async function updateNotificationPreferences(
  organizationId: number,
  emailEnabled: boolean,
  inAppEnabled: boolean,
): Promise<NotificationPreferences> {
  const response = await apiClient.put<NotificationPreferences>(
    `/organizations/${organizationId}/notifications/preferences/`,
    { emailEnabled, inAppEnabled },
  )
  return response.data
}
