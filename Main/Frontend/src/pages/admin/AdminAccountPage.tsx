import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { actOnAccount, getAccount } from '../../api/admin'
import { Button, EmptyState, ReasonDialog, Skeleton, useToast } from '../../components/ui'
import { DashboardHeader, WorkspacePanel } from '../../components/WorkspacePanels'
import { formatWorkspaceDate } from '../../components/workspaceDate'
import { Facts, LoadFailure, StatusBadge } from '../../features/admin/AdminParts'

const actions = {
  suspend: {
    label: 'Suspend account', title: 'Suspend this account?', destructive: true, done: 'Account suspended.',
    message: 'They are signed out on every device at once and cannot sign in until the account is restored.',
  },
  restore: {
    label: 'Restore account', title: 'Restore this account?', destructive: false, done: 'Account restored.',
    message: 'They will be able to sign in again.',
  },
  unlock: {
    label: 'Unlock sign-in', title: 'Unlock this account?', destructive: false, done: 'Account unlocked.',
    message: 'Clears the temporary lock left by wrong password attempts.',
  },
  'password-reset': {
    label: 'Send password code', title: 'Email a password code?', destructive: false,
    done: 'A code was emailed to the account holder.',
    message: 'The account holder receives a 6-digit code and chooses the new password. You never see either.',
  },
} as const

type Action = keyof typeof actions

export default function AdminAccountPage() {
  const id = Number(useParams().id)
  const detail = useQuery({ queryKey: ['admin', 'account', id], queryFn: () => getAccount(id) })
  const [pending, setPending] = useState<Action>()
  const queryClient = useQueryClient()
  const toast = useToast()

  if (detail.isPending) return <div className="workspace"><Skeleton label="Loading account…" rows={5} /></div>
  if (detail.isError) {
    return <div className="workspace"><LoadFailure error={detail.error} what="this account" onRetry={() => void detail.refetch()} /></div>
  }

  const { account, organizations } = detail.data
  const available: Action[] = []
  if (account.lockedUntil) available.push('unlock')
  if (account.status === 'Active') available.push('password-reset')
  if (account.status === 'Suspended') available.push('restore')
  if (account.status === 'Active' || account.status === 'Unverified') available.push('suspend')

  const facts: Array<[string, React.ReactNode]> = [
    ['Status', <StatusBadge status={account.status} />],
    ['Email verified', account.emailConfirmed ? 'Yes' : 'No'],
    ['Platform administrator', account.isPlatformAdmin ? 'Yes' : 'No'],
    ['Created', formatWorkspaceDate(account.createdAt, true)],
  ]
  if (account.lockedUntil) facts.push(['Locked until', formatWorkspaceDate(account.lockedUntil, true)])
  if (account.suspendedAt) facts.push(['Suspended', formatWorkspaceDate(account.suspendedAt, true)])

  return (
    <div className="workspace">
      <DashboardHeader title={account.fullName} description={account.email ?? 'No email address'} context="Account" />
      <p><Link className="workspace-link" to="/admin/accounts">Back to accounts</Link></p>
      <WorkspacePanel title="Account">
        <Facts items={facts} />
        <div className="flex flex-wrap gap-2">
          {available.map((action) => (
            <Button key={action} variant={actions[action].destructive ? 'danger' : 'secondary'} onClick={() => setPending(action)}>
              {actions[action].label}
            </Button>
          ))}
        </div>
        <p><Link className="workspace-link" to={`/admin/audit?userId=${account.id}`}>View this account's history</Link></p>
      </WorkspacePanel>
      <WorkspacePanel title="Organizations">
        {organizations.length === 0
          ? <EmptyState title="Not a member of any organization" />
          : <ul className="workspace-rows">
            {organizations.map((organization) => (
              <li key={organization.id}>
                <Link className="workspace-record-link" to={`/admin/organizations/${organization.id}`}>{organization.name}</Link>
                <span className="workspace-meta">{organization.role.replace(/([a-z])([A-Z])/g, '$1 $2')}</span>
              </li>
            ))}
          </ul>}
      </WorkspacePanel>
      {pending && (
        <ReasonDialog
          title={actions[pending].title}
          message={actions[pending].message}
          confirmLabel={actions[pending].label}
          destructive={actions[pending].destructive}
          onClose={() => setPending(undefined)}
          onSubmit={async (reason) => {
            await actOnAccount(id, pending, reason)
            toast.success(actions[pending].done)
            await queryClient.invalidateQueries({ queryKey: ['admin'] })
          }}
        />
      )}
    </div>
  )
}
