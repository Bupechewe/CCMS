import { Skeleton } from '../components/ui'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import axios from 'axios'
import { changePassword, getAccountContext, updateProfile } from '../api/auth'
import { useAuth } from '../stores/auth/useAuth'
import { DashboardHeader, WorkspacePanel } from '../components/WorkspacePanels'

function accountError(error: unknown, fallback: string) {
  if (!axios.isAxiosError(error)) return fallback
  const details = error.response?.data?.errors?.account as string[] | undefined
  return details?.join(' ') || fallback
}

export default function AccountPage() {
  const profile = useQuery({ queryKey: ['account'], queryFn: getAccountContext })
  const [name, setName] = useState<string>()
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const { signOut } = useAuth()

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

  async function savePassword() {
    setBusy(true)
    setError('')
    setMessage('')
    try {
      await changePassword(currentPassword, newPassword)
      signOut()
    } catch (caught) {
      setError(accountError(caught, 'Unable to change your password.'))
    } finally {
      setBusy(false)
    }
  }

  return <div className="workspace">
    <DashboardHeader title="Account" description="Manage your profile and password." />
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
      <form className="setup-form" onSubmit={(event) => { event.preventDefault(); void savePassword() }}>
        <label htmlFor="current-password">Current password</label>
        <input id="current-password" type="password" className="form-input" autoComplete="current-password"
          required maxLength={256} value={currentPassword} onChange={(event) => setCurrentPassword(event.target.value)} />
        <label htmlFor="new-password">New password</label>
        <input id="new-password" type="password" className="form-input" autoComplete="new-password"
          required minLength={12} maxLength={256} value={newPassword} onChange={(event) => setNewPassword(event.target.value)} />
        <button className="primary-button" disabled={busy}>Change password</button>
      </form>
    </WorkspacePanel>
  </div>
}
