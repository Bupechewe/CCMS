import { Skeleton } from '../components/ui'
import { ArrowRight, ClipboardPlus, ListFilter, RefreshCw } from 'lucide-react'
import { Link } from 'react-router'
import type { OrganizationMembership } from '../api/auth'
import { OrganizationAnalytics } from '../components/OrganizationAnalytics'
import { WorkspaceActivity } from '../components/WorkspaceActivity'
import {
  DashboardHeader, MetricCards, PersonalRows, QueueRows, WorkspaceError, WorkspacePanel,
} from '../components/WorkspacePanels'
import { formatWorkspaceDate } from '../components/workspaceDate'
import { useMyComplaints, useWorkspace } from '../hooks/useWorkspace'
import { priorityLabel } from '../api/organization-profile'
import { usePriorityOptions } from '../hooks/usePriorityOptions'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { canAdminister, getWorkspaceRole } from '../stores/organizations/workspaceRoles'

export default function DashboardPage() {
  const { activeOrganization, isLoading } = useActiveOrganization()
  if (isLoading) return <Skeleton label="Loading your workspace…" variant="cards" />
  const role = getWorkspaceRole(activeOrganization?.role)

  if (activeOrganization && (canAdminister(role) || role === 'handler')) {
    return <StaffDashboard organization={activeOrganization} role={role} />
  }
  if (activeOrganization && role === 'member') {
    return (
      <div className="workspace">
        <DashboardHeader title="Organization workspace" context={activeOrganization.name} description="Browse the complaints visible to your membership.">
          <Link className="workspace-primary" to="/complaints">View complaints<ArrowRight size={17} aria-hidden="true" /></Link>
        </DashboardHeader>
      </div>
    )
  }
  return <ComplainantDashboard organization={role === 'complainant' ? activeOrganization : null} />
}

function StaffDashboard({ organization, role }: {
  organization: OrganizationMembership
  role: 'owner' | 'administrator' | 'handler'
}) {
  const query = useWorkspace()
  const overview = query.data
  const handler = role === 'handler'
  const { data: priorities } = usePriorityOptions(organization.id)
  const urgentLabel = priorityLabel(priorities, 'Urgent')
  const title = role === 'owner' ? 'Organization overview' : handler ? 'My work dashboard' : 'Operations dashboard'
  const metrics = overview && (handler ? [
    { label: 'Assigned to me', value: overview.total, detail: 'All cases currently assigned to you', to: '/complaints' },
    { label: 'New assignments', value: overview.newAssignments, detail: 'Assigned to you in the last 7 days', to: '/complaints?focus=new-assignments' },
    { label: 'In progress', value: overview.inProgress, detail: 'Active cases past their initial state', to: '/complaints?focus=in-progress' },
    { label: 'Awaiting first reply', value: overview.awaitingReply, detail: 'Open cases without a public reply', to: '/complaints?focus=awaiting-response' },
    { label: 'Completed work', value: overview.completed, detail: 'Resolved or closed cases currently assigned to you', to: '/work-history' },
  ] : [
    ...(role === 'owner' ? [{ label: 'Total complaints', value: overview.total, detail: 'All complaints received to date', to: '/complaints' }] : []),
    { label: 'Open backlog', value: overview.open, detail: 'Complaints currently in an open state', to: '/complaints?focus=open' },
    { label: 'Unassigned', value: overview.unassigned, detail: 'Open cases awaiting a handler', to: '/complaints?focus=unassigned', attention: true },
    { label: 'Overdue', value: overview.overdue, detail: 'Open cases past an active SLA deadline', to: '/complaints?focus=overdue&sort=due', attention: true },
    ...(role === 'owner' ? [{ label: 'Resolved', value: overview.resolved, detail: 'Currently resolved and awaiting closure', to: '/complaints?focus=resolved' }]
      : [{ label: 'Awaiting first reply', value: overview.awaitingReply, detail: 'Open cases without a public reply', to: '/complaints?focus=awaiting-response' }]),
  ])

  return (
    <div className="workspace">
      <DashboardHeader title={title} context={organization.name} description={
        role === 'owner' ? 'Monitor complaint outcomes, deadlines, and the work that needs attention.'
          : handler ? 'See what is due and continue work on your assigned cases.'
          : 'Triage complaints, manage assignments, and review department workload.'
      }>
        <button type="button" className="workspace-header-secondary" onClick={() => void query.refetch()} disabled={query.isFetching}>
          <RefreshCw size={17} aria-hidden="true" />{query.isFetching ? 'Refreshing…' : 'Refresh'}
        </button>
        {handler && <Link to="/work-history" className="workspace-header-secondary">Work history</Link>}
        <Link to="/complaints" className="workspace-primary"><ListFilter size={17} aria-hidden="true" />{handler ? 'Open my queue' : 'Open complaint queue'}</Link>
      </DashboardHeader>

      {!handler && <div><Link className="workspace-link" to="/settings/setup">Organization setup<ArrowRight size={16} aria-hidden="true" /></Link></div>}
      {query.isError ? <WorkspaceError message="Unable to load current workload." onRetry={() => void query.refetch()} error={query.error} />
        : !overview || !metrics ? <Skeleton label="Loading current workload…" variant="cards" /> : (
          <>
            <p className="workspace-meta">Current workload as of {formatWorkspaceDate(overview.asOf, true)}</p>
            <MetricCards metrics={metrics} />
            <div className="workspace-grid">
              <WorkspacePanel title={handler ? 'My priority queue' : 'Action centre'}
                action={{ label: 'View open cases', to: '/complaints?focus=open&sort=due' }}>
                <div className="workspace-quick-links">
                  {!handler && <Link to="/complaints?focus=unassigned">{overview.unassigned} unassigned</Link>}
                  <Link to="/complaints?focus=overdue&sort=due">{overview.overdue} overdue</Link>
                  <Link to="/complaints?focus=urgent&sort=priority">{overview.urgent} {urgentLabel === 'Urgent' ? 'urgent' : urgentLabel}</Link>
                  <Link to="/complaints?focus=awaiting-response">{overview.awaitingReply} awaiting reply</Link>
                </div>
                <QueueRows items={overview.focus} mode={handler ? 'handler' : 'staff'} asOf={overview.asOf} priorities={priorities} />
              </WorkspacePanel>
              <WorkspaceActivity organizationId={organization.id} handler={handler} />
            </div>
          </>
        )}
      {!overview && <WorkspaceActivity organizationId={organization.id} handler={handler} />}
      {!handler && <OrganizationAnalytics organizationId={organization.id} organizationName={organization.name} mode={role} />}
    </div>
  )
}

function ComplainantDashboard({ organization }: { organization: OrganizationMembership | null }) {
  const query = useMyComplaints(1, organization?.id)
  const overview = query.data

  return (
    <div className="workspace">
      <DashboardHeader title="My complaint dashboard" context={organization?.name} description="Check the progress of your submissions and see the latest public replies.">
        {organization?.allowRegisteredSubmissions && <Link className="workspace-header-secondary" to={`/public/organizations/${encodeURIComponent(organization.slug)}`}><ClipboardPlus size={17} aria-hidden="true" />Submit a complaint</Link>}
        {!organization && <Link className="workspace-header-secondary" to="/organizations/new"><ClipboardPlus size={17} aria-hidden="true" />Create an organization</Link>}
        <Link className="workspace-primary" to="/my-complaints">View my complaints<ArrowRight size={17} aria-hidden="true" /></Link>
      </DashboardHeader>
      {query.isError ? <WorkspaceError message="Unable to load your complaints." onRetry={() => void query.refetch()} error={query.error} />
        : !overview ? <Skeleton label="Loading your complaints…" rows={3} />
          : <>
            <MetricCards metrics={[
              { label: 'Submitted', value: overview.total, detail: 'Cases submitted with your account' },
              { label: 'Awaiting first reply', value: overview.awaitingReply, detail: 'Open cases without a public reply' },
              { label: 'Resolved', value: overview.resolved, detail: 'Recorded resolution, closure pending' },
              { label: 'Closed', value: overview.closed, detail: 'Cases formally closed' },
            ]} />
            <div className="workspace-grid">
              <WorkspacePanel title="Recent submissions"><PersonalRows items={overview.items.slice(0, 5)} /></WorkspacePanel>
              <WorkspacePanel title="Recent public replies">
                {overview.recentReplies.length > 0 ? <PersonalRows items={overview.recentReplies} />
                  : <p className="workspace-empty">No public replies yet.</p>}
              </WorkspacePanel>
            </div>
          </>}
    </div>
  )
}
