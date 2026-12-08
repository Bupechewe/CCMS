import { Skeleton } from '../components/ui'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import axios from 'axios'
import { getAccountContext, updateProfile } from '../api/auth'
import { PasswordForm } from '../components/PasswordForm'
import { BackupCodesPanel } from '../components/BackupCodesPanel'
import { DeleteAccountPanel } from '../components/DeleteAccountPanel'
import { ChecklistSettingsPanel } from '../components/FirstUseChecklist'
import { DashboardHeader, WorkspacePanel } from '../components/WorkspacePanels'

function accountError(error: unknown, fallback: string) {
  if (!axios.isAxiosError(error)) return fallback
  const details = error.response?.data?.errors?.account as string[] | undefined
  return details?.join(' ') || fallback
}

export default function AccountPage() {
  const profile = useQuery({ queryKey: ['account'], queryFn: getAccountContext })
  const [name, setName] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')

  async function saveName() {
    if (!profile.data) return
    setBusy(true)
    setError('')
    setMessage('')
    try {
      await updateProfile(name ?? profile.data.fullName)
      await profile.refetch()
      setName(undefined)
      setMessage('Profile updated.')
    } catch (caught) {
      setError(accountError(caught, 'Unable to update your profile.'))
    } finally {
      setBusy(false)
    }
  }

  return <div className="workspace">
    <DashboardHeader title="Account" description="Manage your profile, password, backup codes and account." />
    {profile.isPending && <Skeleton label="Loading your profile…" rows={3} />}
    {profile.isError && <p role="alert">Unable to load your profile.</p>}
    {message && <p role="status">{message}</p>}
    {error && <p role="alert" className="workspace-error">{error}</p>}
    {profile.data && <WorkspacePanel title="Profile">
      <p>{profile.data.email}</p>
      <form className="setup-form" onSubmit={(event) => { event.preventDefault(); void saveName() }}>
        <label htmlFor="profile-name">Full name</label>
        <input id="profile-name" className="form-input" autoComplete="name" required maxLength={200}
          value={name ?? profile.data.fullName} onChange={(event) => setName(event.target.value)} />
        <button className="primary-button" disabled={busy}>Save profile</button>
      </form>
    </WorkspacePanel>}
    <WorkspacePanel title="Change password">
      <p>Changing your password signs you out on all devices.</p>
      <PasswordForm />
    </WorkspacePanel>
    <BackupCodesPanel />
    <ChecklistSettingsPanel />
    <DeleteAccountPanel />
  </div>
}
