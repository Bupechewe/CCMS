import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { addPlatformAdmin, getPlatformAdmins, removePlatformAdmin, type AdminAccount } from '../../api/admin'
import { refusalMessage } from '../../api/api-error'
import { Button, EmptyState, ErrorReference, Message, ReasonDialog, Skeleton, useConfirm, useToast } from '../../components/ui'
import { DashboardHeader, WorkspacePanel } from '../../components/WorkspacePanels'
import { LoadFailure, StatusBadge } from '../../features/admin/AdminParts'

const empty = { fullName: '', email: '', reason: '' }

export default function PlatformAdminsPage() {
  const admins = useQuery({ queryKey: ['admin', 'admins'], queryFn: getPlatformAdmins })
  const [form, setForm] = useState(empty)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()
  const [removing, setRemoving] = useState<AdminAccount>()
  const queryClient = useQueryClient()
  const toast = useToast()
  const confirm = useConfirm()
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['admin'] })
  const change = (field: keyof typeof empty) => (event: { target: { value: string } }) =>
    setForm((current) => ({ ...current, [field]: event.target.value }))

  async function add() {
    if (!await confirm({
      title: 'Add a platform administrator?',
      message: `${form.email.trim()} will be able to suspend accounts and organizations and manage other administrators.`,
      confirmLabel: 'Add administrator',
    })) return
    setBusy(true)
    setFailure(undefined)
    try {
      const { codeSent } = await addPlatformAdmin(form.fullName.trim(), form.email.trim(), form.reason.trim())
      toast.success(codeSent
        ? 'Administrator added. A code to set their password was emailed to them.'
        : 'Administrator added, but the email could not be sent. They can use “Forgot password?”.')
      setForm(empty)
      await refresh()
    } catch (error) {
      setFailure({ message: refusalMessage(error, 'Unable to add the administrator.'), error })
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="workspace">
      <DashboardHeader title="Platform administrators" description="Administration accounts are separate: they cannot own or join organizations." />
      <WorkspacePanel title="Current administrators">
        {admins.isPending ? <Skeleton label="Loading administrators…" rows={3} />
          : admins.isError ? <LoadFailure error={admins.error} what="administrators" onRetry={() => void admins.refetch()} />
            : admins.data.length === 0 ? <EmptyState title="No administrators found" />
              : <ul className="workspace-rows">
                {admins.data.map((admin) => (
                  <li key={admin.id}>
                    <div className="min-w-0">
                      <Link className="workspace-record-link" to={`/admin/accounts/${admin.id}`}>{admin.fullName}</Link>
                      <p className="workspace-meta">{admin.email}</p>
                    </div>
                    <div className="workspace-row-state">
                      <StatusBadge status={admin.status} />
                      <Button variant="danger" aria-label={`Remove ${admin.fullName}`} onClick={() => setRemoving(admin)}>Remove</Button>
                    </div>
                  </li>
                ))}
              </ul>}
      </WorkspacePanel>
      <WorkspacePanel title="Add an administrator">
        <p>Use an email address that has no account yet. They receive a code to set their own password.</p>
        <form className="setup-form" onSubmit={(event) => { event.preventDefault(); void add() }}>
          <label htmlFor="admin-name">Full name</label>
          <input id="admin-name" className="form-input" required maxLength={200} value={form.fullName} onChange={change('fullName')} />
          <label htmlFor="admin-email">Email address</label>
          <input id="admin-email" type="email" className="form-input" required maxLength={320} value={form.email} onChange={change('email')} />
          <label htmlFor="admin-reason">Reason (kept in the audit trail)</label>
          <input id="admin-reason" className="form-input" required maxLength={500} value={form.reason} onChange={change('reason')} />
          {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
          <Button type="submit" busy={busy} busyLabel="Adding...">Add administrator</Button>
        </form>
      </WorkspacePanel>
      {removing && (
        <ReasonDialog
          title={`Remove ${removing.fullName}?`}
          message="Their administration account is closed and they are signed out everywhere."
          confirmLabel="Remove administrator"
          destructive
          onClose={() => setRemoving(undefined)}
          onSubmit={async (reason) => {
            await removePlatformAdmin(removing.id, reason)
            toast.success('Administrator removed.')
            await refresh()
          }}
        />
      )}
    </div>
  )
}
