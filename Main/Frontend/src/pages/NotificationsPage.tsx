import { useState } from 'react'
import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Bell, CheckCheck } from 'lucide-react'
import { useLocation, useNavigate } from 'react-router'
import {
  getNotificationPreferences,
  getNotifications,
  markAllNotificationsRead,
  openNotification,
  updateNotificationPreferences,
  type AccountNotification,
  type NotificationPreferences,
} from '../api/notifications'
import { Badge, Button, EmptyState, ErrorReference, shortReference, Skeleton, usePageTitle, useToast } from '../components/ui'
import { DEFAULT_TIME_ZONE } from '../config/timeZone'
import { parseWorkspaceDate } from '../components/workspaceDate'
import { useUnreadCount } from '../hooks/useUnreadCount'
import { useAuth } from '../stores/auth/useAuth'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

function formatDate(value: string): string {
  const date = parseWorkspaceDate(value)
  return Number.isNaN(date.getTime())
    ? 'Unavailable'
    : new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: DEFAULT_TIME_ZONE }).format(date)
}

const unavailableMessage = 'This complaint is no longer available to you.'

export default function NotificationsPage() {
  usePageTitle('Notifications')
  const { user } = useAuth()
  const { activeOrganization, selectOrganization } = useActiveOrganization()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const toast = useToast()
  const unread = useUnreadCount(useLocation().pathname)
  const [notice, setNotice] = useState<string>()

  const inbox = useInfiniteQuery({
    queryKey: ['notifications', 'list', user?.id],
    queryFn: ({ pageParam }) => getNotifications(pageParam),
    initialPageParam: undefined as number | undefined,
    getNextPageParam: (page) => page.nextBeforeId ?? undefined,
    retry: false,
  })
  const items = inbox.data?.pages.flatMap((page) => page.items) ?? []
  const refreshInbox = () => queryClient.invalidateQueries({ queryKey: ['notifications'] })

  const open = useMutation({
    mutationFn: (item: AccountNotification) => openNotification(item.id),
    onMutate: () => setNotice(undefined),
    onSuccess: async (opened) => {
      void refreshInbox()
      if (opened.destination === 'tracking' && opened.reference) {
        void navigate(`/public/complaints/${encodeURIComponent(opened.reference)}/track?mode=registered`)
      } else if (opened.destination === 'complaint' && opened.organizationId && opened.complaintId) {
        const selection = opened.organizationId === activeOrganization?.id
          ? undefined
          : selectOrganization(opened.organizationId)
        void navigate(`/complaints/${opened.complaintId}`)
        await selection
      } else {
        setNotice(unavailableMessage)
      }
    },
  })

  const markAll = useMutation({
    mutationFn: markAllNotificationsRead,
    onSuccess: async () => {
      await refreshInbox()
      toast.success('All notifications marked as read.')
    },
  })

  const failure = open.error ?? markAll.error

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-3xl font-semibold tracking-tight text-slate-900">Notifications</h1>
          <p className="mt-2 text-sm text-slate-600" role="status">{unread} unread notification{unread === 1 ? '' : 's'}</p>
        </div>
        <Button variant="secondary" busy={markAll.isPending} busyLabel="Marking…" disabled={unread === 0} onClick={() => markAll.mutate()}>
          <CheckCheck size={16} aria-hidden="true" />Mark all as read
        </Button>
      </header>

      {notice && <p role="alert" className="workspace-error">{notice}</p>}
      {failure != null && <p role="alert" className="workspace-error">Unable to update your notifications. Try again.<ErrorReference error={failure} /></p>}

      <section className="ui-card" aria-labelledby="inbox-heading">
        <h2 id="inbox-heading" className="flex items-center gap-2 font-semibold text-slate-900"><Bell size={18} aria-hidden="true" />Inbox</h2>
        <div className="mt-3">
          {inbox.isPending ? (
            <Skeleton label="Loading notifications..." rows={4} />
          ) : inbox.isError && items.length === 0 ? (
            <div role="alert" className="workspace-error">
              Notifications are temporarily unavailable.<ErrorReference error={inbox.error} />
              <Button variant="secondary" onClick={() => void inbox.refetch()}>Try again</Button>
            </div>
          ) : items.length === 0 ? (
            <EmptyState title="No notifications yet">Updates about your complaints and your work appear here.</EmptyState>
          ) : (
            <ul className="divide-y divide-slate-100">
              {items.map((item) => (
                <li key={item.id} className={`flex flex-wrap items-start justify-between gap-3 px-3 py-4 ${item.readAt ? '' : 'bg-tint/40'}`}>
                  <div className="min-w-0">
                    <p className="flex flex-wrap items-center gap-2 font-semibold text-slate-800">
                      {item.eventName}
                      {!item.readAt && <Badge>New</Badge>}
                    </p>
                    {item.available ? (
                      <p className="mt-1 break-words text-sm text-slate-700">
                        {item.title}
                        {item.reference && <> · <span title={item.reference}>{shortReference(item.reference)}</span></>}
                      </p>
                    ) : <p className="mt-1 text-sm text-slate-600">{unavailableMessage}</p>}
                    <p className="mt-1 text-xs text-slate-500">
                      {item.organizationName && `${item.organizationName} · `}{formatDate(item.createdAt)}
                    </p>
                  </div>
                  <Button variant="secondary" disabled={open.isPending} onClick={() => open.mutate(item)}
                    aria-label={`Open: ${item.eventName}${item.title ? `, ${item.title}` : ''}`}>
                    Open
                  </Button>
                </li>
              ))}
            </ul>
          )}
          {inbox.hasNextPage && (
            <Button variant="secondary" className="mt-4" busy={inbox.isFetchingNextPage} busyLabel="Loading…" onClick={() => void inbox.fetchNextPage()}>
              Load more
            </Button>
          )}
        </div>
      </section>

      {activeOrganization && (
        <PreferencesCard
          key={activeOrganization.id}
          organizationId={activeOrganization.id}
          title={`Preferences for ${activeOrganization.name}`}
          description="Applies to everything about complaints in this organization."
        />
      )}
      <PreferencesCard
        key="account"
        organizationId={null}
        title={activeOrganization ? 'Preferences for other organizations' : 'Notification preferences'}
        description="Applies to complaints you made to organizations you are not a member of."
      />
    </div>
  )
}

function PreferencesCard({ organizationId, title, description }: { organizationId: number | null; title: string; description: string }) {
  const toast = useToast()
  const queryClient = useQueryClient()
  const userId = useAuth().user?.id
  const queryKey = ['notification-preferences', userId, organizationId]
  const preferences = useQuery({ queryKey, queryFn: () => getNotificationPreferences(organizationId), retry: false })
  const [draft, setDraft] = useState<NotificationPreferences>()
  const values = draft ?? preferences.data
  const save = useMutation({
    mutationFn: (next: NotificationPreferences) => updateNotificationPreferences(organizationId, next.emailEnabled, next.inAppEnabled),
    onSuccess: (saved) => {
      queryClient.setQueryData(queryKey, saved)
      setDraft(undefined)
      toast.success('Notification preferences saved.')
    },
  })

  return (
    <section className="ui-card" aria-label={title}>
      <h2 className="font-semibold text-slate-900">{title}</h2>
      <p className="mt-1 text-sm text-slate-600">{description}</p>
      {preferences.isError ? (
        <p role="alert" className="workspace-error mt-3">Unable to load these preferences.<ErrorReference error={preferences.error} /></p>
      ) : !values ? (
        <div className="mt-3"><Skeleton label="Loading preferences..." rows={2} /></div>
      ) : (
        <>
          <div className="mt-3 grid gap-3 sm:grid-cols-2">
            {([
              ['emailEnabled', 'Email notifications', 'Send updates to your email address.'],
              ['inAppEnabled', 'In-app notifications', 'Keep updates in this inbox.'],
            ] as const).map(([field, label, hint]) => (
              <label key={field} className="flex items-start gap-3 rounded-xl border border-slate-200 p-4">
                <input type="checkbox" name={field} checked={values[field]} disabled={save.isPending}
                  onChange={(event) => setDraft({ ...values, [field]: event.target.checked })} />
                <span>
                  <span className="block text-sm font-semibold text-slate-800">{label}</span>
                  <span className="mt-1 block text-xs text-slate-500">{hint}</span>
                </span>
              </label>
            ))}
          </div>
          {save.isError && <p role="alert" className="workspace-error mt-3">Unable to save these preferences.<ErrorReference error={save.error} /></p>}
          <Button className="mt-4" busy={save.isPending} busyLabel="Saving…" disabled={!draft} onClick={() => save.mutate(values)}>
            Save preferences
          </Button>
        </>
      )}
    </section>
  )
}
