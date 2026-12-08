import { Bell } from 'lucide-react'
import { NavLink, useLocation } from 'react-router'
import { useUnreadCount } from '../hooks/useUnreadCount'

export default function NotificationBell() {
  const unread = useUnreadCount(useLocation().pathname)
  return (
    <NavLink to="/notifications" className="ui-button ui-button-secondary relative px-3" aria-label={`Notifications, ${unread} unread`}>
      <Bell size={20} aria-hidden="true" />
      {unread > 0 && (
        <span className="absolute -right-1.5 -top-1.5 min-w-5 rounded-full bg-danger px-1 text-center text-xs font-bold leading-5 text-white" aria-hidden="true">
          {unread > 99 ? '99+' : unread}
        </span>
      )}
    </NavLink>
  )
}
