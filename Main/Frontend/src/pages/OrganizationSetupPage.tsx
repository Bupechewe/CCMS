import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowRight } from 'lucide-react'
import { Link, useNavigate } from 'react-router'
import { completeOrganizationSetup, type OrganizationMembership } from '../api/auth'
import { getInvitations, getOrganizationMembers, getSubmissionSettings } from '../api/organization-admin'
import { getCategories, getDepartments } from '../api/organization-configuration'
import { DashboardHeader, WorkspaceError, WorkspacePanel } from '../components/WorkspacePanels'
import { useWorkflows } from '../hooks/useWorkflows'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { getWorkspaceRole } from '../stores/organizations/workspaceRoles'

export default function OrganizationSetupPage() {
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const isOwner = getWorkspaceRole(activeOrganization?.role) === 'owner'
  const complete = useMutation({
    mutationFn: () => completeOrganizationSetup(organizationId!),
    onSuccess: ({ setupCompletedAt }) => {
      queryClient.setQueryData<OrganizationMembership[]>(['organizations'], (current) =>
        current?.map((item) => item.id === organizationId ? { ...item, setupCompletedAt } : item))
      void navigate('/dashboard', { replace: true })
    },
  })
  const workflows = useWorkflows(organizationId)
  const intake = useQuery({
    queryKey: ['organization', organizationId, 'setup-intake'],
    queryFn: () => getSubmissionSettings(organizationId!),
    enabled: organizationId !== undefined,
  })
  const classification = useQuery({
    queryKey: ['organization', organizationId, 'setup-classification'],
    queryFn: async () => {
      const [departments, categories] = await Promise.all([getDepartments(organizationId!), getCategories(organizationId!)])
      return { departments: departments.filter((item) => item.isActive).length, categories: categories.filter((item) => item.isActive).length }
    },
    enabled: organizationId !== undefined,
  })
  const team = useQuery({
    queryKey: ['organization', organizationId, 'setup-team'],
    queryFn: async () => {
      const [members, invitations] = await Promise.all([getOrganizationMembers(organizationId!), getInvitations(organizationId!)])
      return {
        handlers: members.filter((member) => member.isActive && getWorkspaceRole(member.role) === 'handler').length,
        administrators: members.filter((member) => member.isActive && getWorkspaceRole(member.role) === 'administrator').length,
        pending: invitations.filter((invite) => invite.status === 'Pending' && getWorkspaceRole(invite.role) === 'handler').length,
      }
    },
    enabled: organizationId !== undefined,
  })
  const current = workflows.data?.find((workflow) => workflow.isCurrentIntake)
  const portalOpen = intake.data?.allowRegisteredSubmissions || intake.data?.allowGuestSubmissions || intake.data?.allowAnonymousSubmissions

  return (
    <div className="workspace">
      <DashboardHeader title="Organization setup" context={activeOrganization?.name}
        description="Review your intake options, decide how cases move through the workflow, and invite your handling team.">
        <Link to="/dashboard" className="workspace-primary">{activeOrganization?.setupCompletedAt ? 'Open dashboard' : 'Continue setup later'}<ArrowRight size={16} aria-hidden="true" /></Link>
      </DashboardHeader>

      <div className="workspace-grid workspace-grid-equal">
        <WorkspacePanel title="Complaint intake" action={{ label: 'Configure intake', to: '/settings#submission' }}>
          {intake.isError ? <WorkspaceError message="Unable to load submission settings." onRetry={() => void intake.refetch()} error={intake.error} />
            : intake.data ? <dl className="setup-pairs">
                <div><dt>Registered submissions</dt><dd>{intake.data.allowRegisteredSubmissions ? 'Enabled' : 'Disabled'}</dd></div>
                <div><dt>Guest submissions</dt><dd>{intake.data.allowGuestSubmissions ? 'Enabled' : 'Disabled'}</dd></div>
                <div><dt>Anonymous submissions</dt><dd>{intake.data.allowAnonymousSubmissions ? 'Enabled' : 'Disabled'}</dd></div>
              </dl> : <p role="status" className="workspace-meta">Loading intake settings…</p>}
          {portalOpen && activeOrganization && <Link to={`/public/organizations/${encodeURIComponent(activeOrganization.slug)}`} className="workspace-secondary">View public portal</Link>}
        </WorkspacePanel>

        <WorkspacePanel title="Organization profile" action={{ label: 'Edit profile', to: '/settings/profile' }}>
          <p className="workspace-meta">Set the name, description and contact information shown on your public portal.</p>
        </WorkspacePanel>

        <WorkspacePanel title="Complaint priorities" action={{ label: 'Manage priorities', to: '/settings/priorities' }}>
          <p className="workspace-meta">Choose how priority levels appear when staff are handling complaints.</p>
        </WorkspacePanel>

        <WorkspacePanel title="Categories and departments" action={{ label: 'Manage configuration', to: '/settings/configuration' }}>
          <p className="workspace-meta">Add options people can select on your complaint form.</p>
          {classification.isError ? <WorkspaceError message="Unable to load classification settings." onRetry={() => void classification.refetch()} error={classification.error} />
            : classification.data ? <dl className="setup-pairs">
                <div><dt>Active categories</dt><dd>{classification.data.categories}</dd></div>
                <div><dt>Active departments</dt><dd>{classification.data.departments}</dd></div>
              </dl> : <p role="status" className="workspace-meta">Loading configuration…</p>}
        </WorkspacePanel>

        <WorkspacePanel title="Complaint workflow" action={{ label: 'Set up workflow', to: '/settings/workflows' }}>
          {workflows.isError ? <WorkspaceError message="Unable to load the current workflow." onRetry={() => void workflows.refetch()} error={workflows.error} />
            : current ? <><p className="font-semibold">{current.name}</p><p className="workspace-meta">Starts in {current.states.find((state) => state.isInitial)?.name}.</p></>
              : workflows.data ? <p className="workspace-meta">Use the standard workflow or design one that fits your organization.</p>
                : <p role="status" className="workspace-meta">Loading workflow…</p>}
        </WorkspacePanel>

        <WorkspacePanel title="Handling team" action={{ label: 'Invite a handler', to: '/settings#invitations' }}>
          <p className="workspace-meta">Invite verified accounts to work on complaints assigned to them.</p>
          {team.isError ? <WorkspaceError message="Unable to load the handling team." onRetry={() => void team.refetch()} error={team.error} />
            : team.data ? <dl className="setup-pairs">
                <div><dt>Active administrators</dt><dd>{team.data.administrators}</dd></div>
                <div><dt>Active handlers</dt><dd>{team.data.handlers}</dd></div>
                <div><dt>Pending handler invitations</dt><dd>{team.data.pending}</dd></div>
              </dl> : <p role="status" className="workspace-meta">Loading team…</p>}
          {isOwner && <Link className="workspace-link" to="/settings#invitations">Invite an administrator</Link>}
        </WorkspacePanel>
        <WorkspacePanel title="Notifications" action={{ label: 'Review notifications', to: '/notifications' }}>
          <p className="workspace-meta">Review how you receive updates about complaints and assignments.</p>
        </WorkspacePanel>
      </div>
      <WorkspacePanel title="Setup progress">
        {activeOrganization?.setupCompletedAt ? <p role="status">Initial setup is complete.</p> :
          <p className="workspace-meta">Finish once you have reviewed the settings you need. You can update them from your dashboard.</p>}
        {isOwner && !activeOrganization?.setupCompletedAt && <button type="button" className="primary-button"
          disabled={complete.isPending} onClick={() => complete.mutate()}>
          {complete.isPending ? 'Completing setup…' : 'Complete initial setup'}
        </button>}
        {complete.isError && <p role="alert" className="workspace-error">Unable to complete setup. Try again.</p>}
      </WorkspacePanel>
    </div>
  )
}
