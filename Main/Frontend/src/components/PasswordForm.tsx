import { useState } from 'react'
import { changePassword } from '../api/auth'
import { refusalMessage } from '../api/api-error'
import { PASSWORD_HINT, passwordSchema } from '../config/password'
import { useAuth } from '../stores/auth/useAuth'
import { Button, ErrorReference, Message, useToast } from './ui'

/** Changes the signed-in account's password, which ends every session including this one. */
export function PasswordForm() {
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error?: unknown }>()
  const { signOut } = useAuth()
  const toast = useToast()

  async function save() {
    const checked = passwordSchema.safeParse(newPassword)
    if (!checked.success) return setFailure({ message: checked.error.issues[0].message })
    setBusy(true)
    setFailure(undefined)
    try {
      await changePassword(currentPassword, newPassword)
      toast.success('Password changed. Sign in with your new password.')
      signOut()
    } catch (error) {
      setFailure({ message: refusalMessage(error, 'Unable to change your password.'), error })
      setBusy(false)
    }
  }

  return (
    <form className="setup-form" noValidate onSubmit={(event) => { event.preventDefault(); void save() }}>
      <label htmlFor="current-password">Current password</label>
      <input id="current-password" type="password" className="form-input" autoComplete="current-password"
        required maxLength={256} value={currentPassword} onChange={(event) => setCurrentPassword(event.target.value)} />
      <label htmlFor="new-password">New password</label>
      <input id="new-password" type="password" className="form-input" autoComplete="new-password"
        required maxLength={128} aria-describedby="new-password-rules"
        value={newPassword} onChange={(event) => setNewPassword(event.target.value)} />
      <p id="new-password-rules" className="workspace-meta">{PASSWORD_HINT}</p>
      {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
      <Button type="submit" busy={busy} busyLabel="Changing password..." disabled={!currentPassword || !newPassword}>
        Change password
      </Button>
    </form>
  )
}
