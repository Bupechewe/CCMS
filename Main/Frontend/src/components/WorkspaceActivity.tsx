import { EmptyState, Skeleton } from './ui'
import { Link } from 'react-router'
import { useWorkspaceActivity } from '../hooks/useWorkspace'
import { WorkspaceError, WorkspacePanel } from './WorkspacePanels'
import { formatWorkspaceDate } from './workspaceDate'

const activityLabels: Record<string, string> = {
  ComplaintSubmitted: 'Complaint received',
  AssignmentChanged: 'Assignment changed',
  ComplaintUnassigned: 'Complaint unassigned',
  StateTransition: 'Workflow status changed',
  Resolved: 'Complaint resolved',
  Closed: 'Complaint closed',
  Reopened: 'Complaint reopened',
  PublicReply: 'Public reply sent',
  ComplainantResponse: 'Complainant replied',
  ComplaintWorkflowPublished: 'Complaint workflow published',
  ComplaintSubmissionSettingsUpdated: 'Submission settings updated',
  MembershipRoleChanged: 'Member role changed',
  MembershipInvitationCreated: 'Member invited',
  MembershipInvitationDeliveryFailed: 'Invitation delivery failed',
  MembershipDeactivated: 'Membership deactivated',
  MembershipReactivated: 'Membership reactivated',
  OrganizationProfileUpdated: 'Organization profile updated',
  OrganizationPriorityOptionsUpdated: 'Priority options updated',
}

export function WorkspaceActivity({ organizationId, handler }: { organizationId: number; handler: boolean }) {
  const query = useWorkspaceActivity(organizationId)
  return (
    <WorkspacePanel title={handler ? 'Recent activity on my cases' : 'Recent operational activity'}>
      {query.isError ? <WorkspaceError message="Unable to load recent activity." onRetry={() => void query.refetch()} error={query.error} />
        : !query.data ? <Skeleton label="Loading recent activity…" rows={4} />
          : query.data.length === 0 ? <EmptyState title="No recent activity to show" />
            : <ol className="workspace-rows">
                {query.data.map((item) => (
                  <li key={item.key}>
                    <div className="min-w-0">
                      <p className="text-sm font-semibold">{activityLabels[item.kind] ?? 'Case updated'}</p>
                      {item.complaintId && <Link className="workspace-record-link" to={`/complaints/${item.complaintId}`}>{item.subject}</Link>}
                    </div>
                    <span className="workspace-meta">{formatWorkspaceDate(item.occurredAt, true)}</span>
                  </li>
                ))}
              </ol>}
    </WorkspacePanel>
  )
}
