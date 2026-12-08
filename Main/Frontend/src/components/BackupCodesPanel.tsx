import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { createBackupCodes, getBackupCodeStatus } from '../api/auth'
import { refusalMessage } from '../api/api-error'
import { Button, ErrorReference, Message, Skeleton, useConfirm, useToast } from './ui'
import { WorkspacePanel } from './WorkspacePanels'
import { formatWorkspaceDate } from './workspaceDate'

/** One-time codes for getting back into an account whose email address can no longer be used. */
export function BackupCodesPanel() {
  const status = useQuery({ queryKey: ['backup-codes'], queryFn: getBackupCodeStatus })
  const [password, setPassword] = useState('')
  const [codes, setCodes] = useState<string[]>()
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()
  const confirm = useConfirm()
  const toast = useToast()
  const hasCodes = Boolean(status.data?.createdAt)

  async function create() {
    if (hasCodes && !await confirm({
      title: 'Replace your backup codes?',
      message: 'Your current codes stop working as soon as the new ones are made.',
      confirmLabel: 'Replace codes',
      destructive: true,
    })) return
    setBusy(true)
    setFailure(undefined)
    try {
      setCodes(await createBackupCodes(password))
      setPassword('')
      await status.refetch()
    } catch (error) {
      setFailure({ message: refusalMessage(error, 'Unable to create backup codes.'), error })
    } finally {
      setBusy(false)
    }
  }

  async function copy() {
    try {
      await navigator.clipboard.writeText(codes!.join('\n'))
      toast.success('Backup codes copied.')
    } catch {
      toast.error('Copying is not available. Select the codes and copy them yourself.')
    }
  }

  return (
    <WorkspacePanel title="Backup codes">
      <p>
        A backup code lets you recover your account with a new email address. Without one, an account whose email is lost
        cannot be recovered.
      </p>
      {status.isPending ? <Skeleton label="Checking your backup codes…" rows={1} />
        : status.isError ? <Message tone="error">Unable to check your backup codes.<ErrorReference error={status.error} /></Message>
          : <p className="workspace-meta">
            {status.data.createdAt
              ? `${status.data.remaining} of 10 codes unused. Created ${formatWorkspaceDate(status.data.createdAt)}.`
              : 'You have no backup codes yet.'}
          </p>}

      {codes ? (
        <div className="page-enter grid gap-3">
          <Message tone="warning">
            Save these now, somewhere other than your email. They are shown only this once, and each works once.
          </Message>
          <ul className="backup-codes" aria-label="Your new backup codes">
            {codes.map((code) => <li key={code}>{code}</li>)}
          </ul>
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" onClick={() => void copy()}>Copy all</Button>
            <Button onClick={() => setCodes(undefined)}>I have saved them</Button>
          </div>
        </div>
      ) : (
        <form className="setup-form" onSubmit={(event) => { event.preventDefault(); void create() }}>
          <label htmlFor="backup-password">Password to confirm it is you</label>
          <input id="backup-password" type="password" className="form-input" autoComplete="current-password"
            required maxLength={256} value={password} onChange={(event) => setPassword(event.target.value)} />
          {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
          <Button type="submit" busy={busy} busyLabel="Creating codes..." disabled={!password || status.isPending}>
            {hasCodes ? 'Make new codes' : 'Create backup codes'}
          </Button>
        </form>
      )}
    </WorkspacePanel>
  )
}
