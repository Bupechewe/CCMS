import { Skeleton } from '../components/ui'
import { useEffect, useState } from 'react'
import axios from 'axios'
import { Bell, CheckCheck, RefreshCw } from 'lucide-react'
import { Link } from 'react-router'
import {
  getNotifications,
  getNotificationPreferences,
  getUnreadCount,
  markNotificationRead,
  updateNotificationPreferences,
  type InAppNotification,
  type NotificationPreferences,
} from '../api/notifications'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

import { DEFAULT_TIME_ZONE } from '../config/timeZone'

function formatDate(value: string): string {
  const date = new Date(value)
  return Number.isNaN(date.getTime())
    ? 'Unavailable'
    : new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: DEFAULT_TIME_ZONE }).format(date)
}

export default function NotificationsPage() {
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id
  const [notifications, setNotifications] = useState<InAppNotification[]>([])
  const [unreadCount, setUnreadCount] = useState<number | null>(null)
  const [preferences, setPreferences] = useState<NotificationPreferences | null>(null)
  const [nextBeforeId, setNextBeforeId] = useState<number | null>(null)
  const [loading, setLoading] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function load(reset = true) {
    if (!organizationId) return
    setLoading(true)
    setError(null)
    try {
      const [list, count, preferenceValues] = await Promise.all([
        getNotifications(organizationId, {
          limit: 20,
          beforeId: reset ? undefined : nextBeforeId ?? undefined,
        }),
        getUnreadCount(organizationId),
        getNotificationPreferences(organizationId),
      ])
      setNotifications((current) => reset ? list.items : [...current, ...list.items])
      setNextBeforeId(list.nextBeforeId)
      setUnreadCount(count)
      setPreferences(preferenceValues)
    } catch (caught) {
      setError(
        axios.isAxiosError(caught) && caught.response?.status === 403
          ? 'This account cannot access notifications for the active organization.'
          : 'Notifications are temporarily unavailable.',
      )
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    if (!organizationId) return

    void Promise.resolve().then(async () => {
      setLoading(true)
      setError(null)
      try {
        const [list, count, preferenceValues] = await Promise.all([
          getNotifications(organizationId, { limit: 20 }),
          getUnreadCount(organizationId),
          getNotificationPreferences(organizationId),
        ])
        setNotifications(list.items)
        setNextBeforeId(list.nextBeforeId)
        setUnreadCount(count)
        setPreferences(preferenceValues)
      } catch (caught) {
        setError(axios.isAxiosError(caught) && caught.response?.status === 403
          ? 'This account cannot access notifications for the active organization.'
          : 'Notifications are temporarily unavailable.')
      } finally {
        setLoading(false)
      }
    })
  }, [organizationId])

  async function markRead(notification: InAppNotification) {
    if (!organizationId || notification.readAt) return
    setBusy(true)
    setError(null)
    try {
      const result = await markNotificationRead(organizationId, notification.id)
      setNotifications((current) => current.map((item) => item.id === notification.id ? { ...item, readAt: result.readAt } : item))
      setUnreadCount((current) => current == null ? null : Math.max(0, current - 1))
    } catch {
      setError('Unable to mark this notification as read.')
    } finally {
      setBusy(false)
    }
  }

  async function savePreferences() {
    if (!organizationId || !preferences) return
    setBusy(true)
    setError(null)
    try {
      const saved = await updateNotificationPreferences(
        organizationId,
        preferences.emailEnabled,
        preferences.inAppEnabled,
      )
      setPreferences(saved)
    } catch {
      setError('Unable to save notification preferences.')
    } finally {
      setBusy(false)
    }
  }

  if (!activeOrganization) {
    return <div className="rounded-xl border border-slate-200 bg-white p-6 text-sm text-slate-600">Select an organization to view notifications.</div>
  }

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <header className="flex flex-wrap items-end justify-between gap-4"><div><p className="text-sm font-medium text-link">{activeOrganization.name}</p><h1 className="mt-2 text-3xl font-semibold tracking-tight text-slate-900">Notifications</h1><p className="mt-2 text-sm text-slate-600">{unreadCount == null ? 'Unread status unavailable' : `${unreadCount} unread notification${unreadCount === 1 ? '' : 's'}`}</p></div><button type="button" disabled={loading} onClick={() => void load(true)} className="inline-flex items-center gap-2 rounded-lg border border-slate-200 bg-white px-3 py-2 text-sm font-medium text-slate-700"><RefreshCw size={16} aria-hidden="true" />Refresh</button></header>

      {error && <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-4 text-sm text-red-700">{error}</div>}

      {preferences && (
        <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm"><h2 className="font-semibold text-slate-900">Notification preferences</h2><div className="mt-4 grid gap-3 sm:grid-cols-2"><label className="flex items-start gap-3 rounded-xl border border-slate-200 p-4"><input type="checkbox" checked={preferences.emailEnabled} disabled={busy} onChange={(event) => setPreferences({ ...preferences, emailEnabled: event.target.checked })} /><span><span className="block text-sm font-semibold text-slate-800">Email notifications</span><span className="mt-1 block text-xs text-slate-500">Receive eligible complaint events by email.</span></span></label><label className="flex items-start gap-3 rounded-xl border border-slate-200 p-4"><input type="checkbox" checked={preferences.inAppEnabled} disabled={busy} onChange={(event) => setPreferences({ ...preferences, inAppEnabled: event.target.checked })} /><span><span className="block text-sm font-semibold text-slate-800">In-app notifications</span><span className="mt-1 block text-xs text-slate-500">Keep events available in this notification inbox.</span></span></label></div><button type="button" disabled={busy} onClick={() => void savePreferences()} className="primary-button mt-4">{busy ? 'Saving...' : 'Save preferences'}</button></section>
      )}

      <section className="rounded-2xl border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-100 px-6 py-5"><h2 className="flex items-center gap-2 font-semibold text-slate-900"><Bell size={18} aria-hidden="true" />Inbox</h2></div>
        <div className="px-6 py-5">
          {loading && notifications.length === 0 ? (
            <Skeleton label="Loading notifications..." rows={4} />
          ) : notifications.length === 0 ? (
            <p className="text-sm text-slate-500">No notifications in this organization.</p>
          ) : (
            <ul className="divide-y divide-slate-100">
              {notifications.map((notification) => (
                <li key={notification.id} className={`py-4 ${notification.readAt ? '' : 'bg-tint/40'}`}>
                  <div className="flex flex-wrap items-start justify-between gap-3">
                    <div>
                      <p className="font-medium text-slate-800">{notification.eventType}</p>
                      <p className="mt-1 text-xs text-slate-500">{formatDate(notification.createdAt)}</p>
                      {notification.complaintId && <Link to={`/complaints/${notification.complaintId}`} className="mt-2 inline-flex text-sm font-semibold text-link">Open complaint</Link>}
                    </div>
                    <button type="button" disabled={busy || Boolean(notification.readAt)} onClick={() => void markRead(notification)} className="inline-flex items-center gap-1 rounded-lg border border-slate-200 px-3 py-2 text-xs font-semibold text-slate-700"><CheckCheck size={14} aria-hidden="true" />{notification.readAt ? 'Read' : 'Mark read'}</button>
                  </div>
                </li>
              ))}
            </ul>
          )}
          {nextBeforeId && <button type="button" disabled={loading} onClick={() => void load(false)} className="mt-5 rounded-lg border border-slate-200 px-4 py-2 text-sm font-semibold text-slate-700">Load more</button>}
        </div>
      </section>
    </div>
  )
}
