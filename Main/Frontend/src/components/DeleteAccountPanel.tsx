import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { getDeletionStatus, requestAccountDeletion } from '../api/account-deletion'
import { apiError, refusalMessage } from '../api/api-error'
import { useAuth } from '../stores/auth/useAuth'
import { Button, ErrorReference, Message, Skeleton, useConfirm } from './ui'
import { accountNoticeKey } from './account-notice'
import { WorkspacePanel } from './WorkspacePanels'

export function DeleteAccountPanel() {
  const status = useQuery({ queryKey: ['account-deletion'], queryFn: getDeletionStatus, staleTime: 0 })
  const { signOut } = useAuth()
  const confirm = useConfirm()
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()

  async function remove(graceDays: number) {
    if (!await confirm({
      title: 'Delete your account?',
      message: `You are signed out everywhere at once. You have ${graceDays} days to change your mind by signing in. After that it cannot be undone.`,
      confirmLabel: 'Delete my account',
      destructive: true,
    })) return
    setBusy(true)
    setFailure(undefined)
    try {
      const result = await requestAccountDeletion(password)
      try { sessionStorage.setItem(accountNoticeKey, result.message) } catch { /* storage unavailable */ }
      // Signing out here leads to the sign-in page, which shows the notice.
      signOut()
    } catch (error) {
      if (apiError(error)?.code === 'deletion_blocked') await status.refetch()
      setFailure({ message: refusalMessage(error, 'Unable to delete your account.'), error })
      setBusy(false)
    }
  }

  return (
    <WorkspacePanel title="Delete account">
      {status.isPending && <Skeleton label="Checking your account…" rows={2} />}
      {status.isError && <>
        <Message tone="error">Unable to check your account.<ErrorReference error={status.error} /></Message>
        <Button variant="secondary" onClick={() => void status.refetch()}>Try again</Button>
      </>}
      {status.data?.blockers && <>
        <p>
          Your account is deactivated straight away and you have {status.data.graceDays} days to cancel. After that your
          name, email address and profile are removed. Complaints, messages and audit records are kept.
        </p>
        {status.data.blockers.length > 0 ? (
          <>
            <Message tone="warning">You can delete your account after you have handed over these duties.</Message>
            <ul className="blocker-list" aria-label="Duties to hand over">
              {status.data.blockers.map((blocker) => (
                <li key={`${blocker.code}:${blocker.organizationName ?? ''}`}>
                  <p>{blocker.message}</p>
                  {blocker.complaintReferences.length > 0 &&
                    <p className="workspace-meta">{blocker.complaintReferences.join(', ')}</p>}
                </li>
              ))}
            </ul>
            <Button variant="secondary" busy={status.isFetching} busyLabel="Checking..."
              onClick={() => void status.refetch()}>Check again</Button>
          </>
        ) : (
          <form className="setup-form" onSubmit={(event) => { event.preventDefault(); void remove(status.data.graceDays) }}>
            <label htmlFor="delete-password">Password to confirm deletion</label>
            <input id="delete-password" type="password" className="form-input" autoComplete="current-password"
              required maxLength={256} value={password} onChange={(event) => setPassword(event.target.value)} />
            <Button type="submit" variant="danger" busy={busy} busyLabel="Deleting..." disabled={!password}>
              Delete my account
            </Button>
          </form>
        )}
        {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
      </>}
    </WorkspacePanel>
  )
}
