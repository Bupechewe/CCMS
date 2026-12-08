import { AuthLayout } from '../components/AuthLayout'
import { PasswordForm } from '../components/PasswordForm'
import { usePageTitle } from '../components/ui'
import { useConfirmedSignOut } from '../features/auth/useConfirmedSignOut'

/** Shown until an account that was given a starting password has chosen its own. */
export default function ForcedPasswordPage() {
  usePageTitle('Change your password')
  const { signOutEverywhere } = useConfirmedSignOut()
  return (
    <AuthLayout title="Change your password" description="Choose your own password before continuing. You will then sign in again.">
      <PasswordForm />
      <button type="button" className="ui-link-button mt-4" onClick={() => void signOutEverywhere()}>Sign out</button>
    </AuthLayout>
  )
}
