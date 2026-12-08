import { useState, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { actOnOrganization, getOrganization, getRestorePreview } from '../../api/admin'
import { Button, EmptyState, Message, ReasonDialog, Skeleton, useToast } from '../../components/ui'
import { DashboardHeader, WorkspacePanel } from '../../components/WorkspacePanels'
import { formatWorkspaceDate } from '../../components/workspaceDate'
import { Facts, LoadFailure, StatusBadge } from '../../features/admin/AdminParts'

/** What the next cleanup would delete, read afresh each time the restore dialog opens. */
function DueForDeletion({ id }: { id: number }) {
  const preview = useQuery({ queryKey: ['admin', 'restore-preview', id], queryFn: () => getRestorePreview(id), gcTime: 0 })
  if (preview.isPending) return <Skeleton label="Checking what is due for deletion…" rows={2} />
  if (preview.isError) return <LoadFailure error={preview.error} what="what is due for deletion" onRetry={() => void preview.refetch()} />
  const { anonymousComplaints, attachmentFiles } = preview.data
  return (
    <Message tone={anonymousComplaints || attachmentFiles ? 'warning' : 'info'} className="mt-3">
      {anonymousComplaints || attachmentFiles
        ? `Due for deletion at the next cleanup after restoring: ${anonymousComplaints} anonymous complaint(s) and ${attachmentFiles} attached file(s).`
        : 'Nothing is due for deletion at the next cleanup.'}
    </Message>
  )
}

export default function AdminOrganizationPage() {
  const id = Number(useParams().id)
  const detail = useQuery({ queryKey: ['admin', 'organization', id], queryFn: () => getOrganization(id) })
  const [pending, setPending] = useState<'suspend' | 'restore'>()
  const queryClient = useQueryClient()
  const toast = useToast()

  if (detail.isPending) return <div className="workspace"><Skeleton label="Loading organization…" rows={5} /></div>
  if (detail.isError) {
    return <div className="workspace">
      <LoadFailure error={detail.error} what="this organization" onRetry={() => void detail.refetch()} />
    </div>
  }

  const { organization, owners } = detail.data
  const restoring = pending === 'restore'
  const facts: Array<[string, ReactNode]> = [
    ['Status', <StatusBadge status={organization.status} />],
    ['Members', organization.memberCount],
    ['Created', formatWorkspaceDate(organization.createdAt, true)],
  ]
  if (organization.suspendedAt) facts.push(['Suspended', formatWorkspaceDate(organization.suspendedAt, true)])

  return (
    <div className="workspace">
      <DashboardHeader title={organization.name} description={organization.slug} context="Organization" />
      <p><Link className="workspace-link" to="/admin/organizations">Back to organizations</Link></p>
      <WorkspacePanel title="Organization">
        <Facts items={facts} />
        <div className="flex flex-wrap gap-2">
          {organization.status === 'Active' && <Button variant="danger" onClick={() => setPending('suspend')}>Suspend organization</Button>}
          {organization.status === 'Suspended' && <Button variant="secondary" onClick={() => setPending('restore')}>Restore organization</Button>}
        </div>
        <p><Link className="workspace-link" to={`/admin/audit?organizationId=${organization.id}`}>View this organization's history</Link></p>
      </WorkspacePanel>
      <WorkspacePanel title="Owners">
        {owners.length === 0
          ? <EmptyState title="No active owner" />
          : <ul className="workspace-rows">
            {owners.map((owner) => (
              <li key={owner.id}>
                <Link className="workspace-record-link" to={`/admin/accounts/${owner.id}`}>{owner.fullName}</Link>
                <span className="workspace-meta">{owner.email}</span>
              </li>
            ))}
          </ul>}
      </WorkspacePanel>
      {pending && (
        <ReasonDialog
          title={restoring ? 'Restore this organization?' : 'Suspend this organization?'}
          message={restoring
            ? 'Staff regain access, new complaints and messages are accepted again, and scheduled deletion resumes.'
            : 'Staff lose access, no new complaints or messages are accepted, complainants can only read their tracking page, and scheduled deletion pauses.'}
          confirmLabel={restoring ? 'Restore organization' : 'Suspend organization'}
          destructive={!restoring}
          onClose={() => setPending(undefined)}
          onSubmit={async (reason) => {
            await actOnOrganization(id, pending, reason)
            toast.success(restoring ? 'Organization restored.' : 'Organization suspended.')
            await queryClient.invalidateQueries({ queryKey: ['admin'] })
          }}
        >
          {restoring && <DueForDeletion id={id} />}
        </ReasonDialog>
      )}
    </div>
  )
}
