import { EmptyState, Skeleton } from './ui'
import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { getCaseActivity, getCaseSla, type CaseActivity } from '../api/complaint-activity'
import { priorityLabel } from '../api/organization-profile'
import { usePriorityOptions } from '../hooks/usePriorityOptions'
import { WorkspaceError, WorkspacePanel } from './WorkspacePanels'
import { formatWorkspaceDate } from './workspaceDate'

const labels: Record<string, string> = {
  ComplaintSubmitted: 'Complaint received',
  AssignmentChanged: 'Assignment changed',
  PriorityChanged: 'Priority changed',
  StateTransition: 'Workflow state changed',
  Resolved: 'Complaint resolved',
  Closed: 'Complaint closed',
  Reopened: 'Complaint reopened',
  PublicReply: 'Public reply sent',
  ComplainantResponse: 'Complainant replied',
  InternalNote: 'Internal note added',
  AttachmentUploaded: 'Attachment uploaded',
  AttachmentDeleted: 'Attachment deleted',
  ClassificationChanged: 'Classification changed',
}

export default function ComplaintActivity({ organizationId, complaintId }: { organizationId: number; complaintId: number }) {
  const { data: priorities } = usePriorityOptions(organizationId)
  const activity = useInfiniteQuery({
    queryKey: ['organization', organizationId, 'complaint-activity', complaintId],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ signal, pageParam }) => getCaseActivity(organizationId, complaintId, signal, pageParam),
    getNextPageParam: (last) => last.nextCursor ?? undefined,
  })
  const sla = useQuery({
    queryKey: ['organization', organizationId, 'complaint-sla', complaintId],
    queryFn: ({ signal }) => getCaseSla(organizationId, complaintId, signal),
  })
  const cycle = sla.data?.cycles.at(-1)
  const events = activity.data?.pages.flatMap((page) => page.items) ?? []

  return (
    <div className="workspace-grid">
      <WorkspacePanel title="Case activity">
        {activity.isPending ? <Skeleton label="Loading case activity…" rows={4} />
          : !activity.data && activity.isError ? <WorkspaceError message="Unable to load case activity." onRetry={() => void activity.refetch()} error={activity.error} />
            : events.length === 0 ? <EmptyState title="No case activity has been recorded" /> : (
              <ol className="case-timeline">
                {events.map((event) => <ActivityRow event={event} describePriority={(value) => priorityLabel(priorities, value)} key={`${event.source}:${event.sourceId}`} />)}
              </ol>
            )}
        {activity.isFetchNextPageError && <p role="alert" className="workspace-error">Unable to load older activity. Try again.</p>}
        {activity.hasNextPage && <button type="button" className="workspace-secondary" disabled={activity.isFetchingNextPage}
          onClick={() => void activity.fetchNextPage()}>{activity.isFetchingNextPage ? 'Loading older activity…' : 'Load older activity'}</button>}
      </WorkspacePanel>

      <WorkspacePanel title="Service deadlines">
        {sla.isPending ? <Skeleton label="Loading service deadlines…" rows={2} />
          : sla.isError ? <WorkspaceError message="Unable to load service deadlines." onRetry={() => void sla.refetch()} error={sla.error} />
            : !cycle ? <p className="workspace-empty">This complaint has no recorded SLA targets.</p> : (
              <>
                <p className="workspace-meta">{cycle.isCurrent ? 'Current SLA cycle' : 'Most recent SLA cycle'} {cycle.cycleNumber}</p>
                <div className="workspace-metrics">
                  <Deadline label="First public response" due={cycle.responseDueAt} completed={cycle.firstResponseAt}
                    overdue={cycle.responseOverdue} current={cycle.isCurrent} />
                  <Deadline label="Resolution" due={cycle.resolutionDueAt} completed={cycle.resolvedAt}
                    overdue={cycle.resolutionOverdue} current={cycle.isCurrent} />
                </div>
              </>
            )}
      </WorkspacePanel>
    </div>
  )
}

function ActivityRow({ event, describePriority }: { event: CaseActivity; describePriority: (value: string) => string }) {
  const title = event.eventType === 'SlaEscalated'
    ? event.detail === 'Response' ? 'Response deadline escalated' : 'Resolution deadline escalated'
    : labels[event.eventType] ?? 'Case updated'
  const previous = event.previous && event.source === 'Priority' ? describePriority(event.previous) : event.previous
  const current = event.current && event.source === 'Priority' ? describePriority(event.current) : event.current
  const movement = previous || current
    ? `${previous ?? (event.source === 'Assignment' ? 'Unassigned' : 'Initial')} → ${current ?? 'Unassigned'}`
    : null
  const detail = event.source === 'Priority' || event.source === 'Sla' ? null : event.detail

  return (
    <li>
      <div className="flex flex-wrap items-center gap-2">
        <h3>{title}</h3>
        {event.visibility === 'Internal' && <span className="case-visibility">Staff only</span>}
      </div>
      <p className="workspace-meta">{formatWorkspaceDate(event.occurredAt, true)}{event.actorName && ` · ${event.actorName}`}</p>
      {movement && <p className="mt-1 text-sm break-words">{movement}</p>}
      {detail && <p className="mt-1 text-sm whitespace-pre-wrap break-words">{detail}</p>}
      {event.resolutionSummary && <p className="mt-1 text-sm whitespace-pre-wrap break-words">Resolution summary: {event.resolutionSummary}</p>}
    </li>
  )
}

function Deadline({ label, due, completed, overdue, current }: {
  label: string; due: string; completed: string | null; overdue: boolean; current: boolean
}) {
  const status = completed ? (overdue ? 'Completed late' : 'Met')
    : overdue ? 'Overdue' : current ? 'Pending' : 'Cycle ended'
  return (
    <dl className="workspace-metric">
      <dt>{label}</dt>
      <dd className="font-semibold mt-1">{status}</dd>
      <dd className="workspace-meta">Due {formatWorkspaceDate(due, true)}</dd>
      {completed && <dd className="workspace-meta">Completed {formatWorkspaceDate(completed, true)}</dd>}
    </dl>
  )
}
