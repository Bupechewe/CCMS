import { canRetry, failureMessage } from './ui/errors'
import { ErrorReference } from './ui/ErrorReference'
import { EmptyState } from './ui/EmptyState'
import { ArrowRight, ChevronLeft, ChevronRight } from 'lucide-react'
import { Link } from 'react-router'
import type { ReactNode } from 'react'
import { priorityLabel, type PriorityOption } from '../api/organization-profile'
import type { PersonalComplaint, WorkItem } from '../api/workspace'

import { formatWorkspaceDate, parseWorkspaceDate } from './workspaceDate'
import { usePageTitle } from './ui/usePageTitle'
import { shortReference } from './ui/reference'

export function DashboardHeader({ title, context, description, children }: {
  title: string
  context?: string
  description: string
  children?: ReactNode
}) {
  usePageTitle(title)
  return (
    <header className="workspace-heading">
      <div>
        {context && <p className="workspace-heading-context">{context}</p>}
        <h1>{title}</h1>
        <p>{description}</p>
      </div>
      {children && <div className="flex flex-wrap gap-2">{children}</div>}
    </header>
  )
}

export function WorkspacePanel({ title, children, action }: {
  title: string
  children: ReactNode
  action?: { label: string; to: string }
}) {
  return (
    <section className="workspace-panel">
      <div className="workspace-panel-heading">
        <h2>{title}</h2>
        {action && <Link className="workspace-link" to={action.to}>{action.label}<ArrowRight size={16} aria-hidden="true" /></Link>}
      </div>
      {children}
    </section>
  )
}

export function MetricCards({ metrics }: {
  metrics: Array<{ label: string; value: number | null | undefined; detail: string; to?: string; attention?: boolean }>
}) {
  return (
    <dl className="workspace-metrics">
      {metrics.map(({ label, value, detail, to, attention }) => (
        <div className={attention && value != null && value > 0 ? 'workspace-metric workspace-metric-attention' : 'workspace-metric'} key={label}>
          <dt>{label}</dt>
          <dd className="workspace-metric-value">
            {value == null ? <span className="workspace-meta">Unavailable</span>
              : to ? <Link to={to} aria-label={`View ${value.toLocaleString()} ${label.toLowerCase()}`}>{value.toLocaleString()}<ArrowRight size={16} aria-hidden="true" /></Link>
                : value.toLocaleString()}
          </dd>
          <dd className="workspace-meta">{detail}</dd>
        </div>
      ))}
    </dl>
  )
}

export function QueueRows({ items, mode = 'staff', asOf = new Date().toISOString(), priorities, emptyAction }: {
  items: WorkItem[]
  emptyAction?: ReactNode
  mode?: 'staff' | 'handler'
  asOf?: string
  priorities?: PriorityOption[]
}) {
  if (items.length === 0) return <EmptyState title="No complaints match this view" action={emptyAction}>New complaints appear here as soon as they are submitted.</EmptyState>
  return (
    <ul className="workspace-rows">
      {items.map((item) => {
        const overdue = item.nextDueAt && parseWorkspaceDate(item.nextDueAt) <= parseWorkspaceDate(asOf)
        return <li key={item.id}>
          <div className="min-w-0">
            <Link className="workspace-record-link" to={`/complaints/${item.id}`}>{item.subject}</Link>
            <p className="workspace-reference" title={item.publicReference ?? undefined}>{item.publicReference ? shortReference(item.publicReference) : `Complaint #${item.id}`}</p>
            <p className="workspace-meta">
              {mode === 'handler' ? (item.assignedAt ? `Assigned ${formatWorkspaceDate(item.assignedAt)}` : 'Assignment date unavailable') : item.assignedTo ?? 'Unassigned'}
              {' · '}{item.updatedAt ? `Updated ${formatWorkspaceDate(item.updatedAt)}` : `Submitted ${formatWorkspaceDate(item.submittedAt)}`}
            </p>
          </div>
          <div className="workspace-row-state">
            <span className="workspace-status">{item.status}</span>
            <span className={`workspace-priority workspace-priority-${item.priority.toLowerCase()}`}>{priorityLabel(priorities, item.priority)} priority</span>
            {item.nextDueAt && (
              <span className={overdue ? 'workspace-priority workspace-priority-urgent' : 'workspace-meta'}>
                {overdue ? 'Overdue' : 'Due'} {formatWorkspaceDate(item.nextDueAt, true)}
              </span>
            )}
          </div>
        </li>
      })}
    </ul>
  )
}

export function PersonalRows({ items }: { items: PersonalComplaint[] }) {
  if (items.length === 0) return <EmptyState title="No complaints yet" action={<Link to="/track" className="workspace-secondary">Track a complaint</Link>}>Complaints you submit while signed in appear here.</EmptyState>
  return (
    <ul className="workspace-rows">
      {items.map((item) => (
        <li key={item.id}>
          <div className="min-w-0">
            {item.reference ? (
              <Link className="workspace-record-link" to={`/public/complaints/${encodeURIComponent(item.reference)}/track?mode=registered`}>{item.subject}</Link>
            ) : <p className="workspace-record-link">{item.subject}</p>}
            {item.reference && <p className="workspace-reference" title={item.reference}>{shortReference(item.reference)}</p>}
            <p className="workspace-meta">{item.organization} · Submitted {formatWorkspaceDate(item.submittedAt)}</p>
          </div>
          <div className="workspace-row-state">
            <span className="workspace-status">{item.status}</span>
            {!item.reference ? <span className="workspace-meta">Online tracking unavailable</span> : item.lastPublicReplyAt && <span className="workspace-meta">Reply on {formatWorkspaceDate(item.lastPublicReplyAt)}</span>}
          </div>
        </li>
      ))}
    </ul>
  )
}

export function Pager({ page, hasMore, onChange }: { page: number; hasMore: boolean; onChange: (page: number) => void }) {
  if (page === 1 && !hasMore) return null
  return (
    <nav className="workspace-pager" aria-label="Pagination">
      <button type="button" className="workspace-secondary" disabled={page === 1} onClick={() => onChange(page - 1)}><ChevronLeft size={16} aria-hidden="true" />Previous</button>
      <span>Page {page}</span>
      <button type="button" className="workspace-secondary" disabled={!hasMore} onClick={() => onChange(page + 1)}>Next<ChevronRight size={16} aria-hidden="true" /></button>
    </nav>
  )
}

export function WorkspaceError({ message, onRetry, error }: { message: string; onRetry: () => void; error?: unknown }) {
  // The cause (offline, no access, server problem) replaces the generic text when it is known.
  return (
    <div className="workspace-error" role="alert">
      <p>{failureMessage(error, message)}<ErrorReference error={error} /></p>
      {canRetry(error) && <button type="button" className="workspace-secondary" onClick={onRetry}>Try again</button>}
    </div>
  )
}
