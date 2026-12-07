import { useEffect, useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import axios from 'axios'
import { ArrowRight, ClipboardList, CircleCheck, CircleAlert } from 'lucide-react'
import { Link, useSearchParams } from 'react-router'
import { confirmEmail } from '../api/auth'
import { entryDestination, registrationDestination, rememberInvitation, rememberRegistrationDestination } from '../features/auth/entry-continuation'

export default function VerifyEmailPage() {
  usePageTitle('Verify your email')
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId')
  const token = searchParams.get('token')
  const [invitation] = useState(() => new URLSearchParams(window.location.hash.slice(1)).get('invitation'))
  const [returnTo] = useState(() => invitation ? '/accept-invitation' :
    entryDestination(searchParams.get('continue')) ?? registrationDestination())
  const missingRequest = !userId || !token
  const [status, setStatus] = useState<'pending' | 'success' | 'error'>(
    missingRequest ? 'error' : 'pending',
  )
  const [message, setMessage] = useState(
    missingRequest
      ? 'This verification link is missing required information.'
      : 'Verifying your email address...',
  )

  useEffect(() => {
    if (missingRequest) return

    let cancelled = false

    confirmEmail({ userId, token })
      .then((response) => {
        if (cancelled) return
        setStatus('success')
        setMessage(response.message)
        if (invitation) rememberInvitation(invitation)
        rememberRegistrationDestination(returnTo)
        window.history.replaceState(window.history.state, '', '/verify-email')
      })
      .catch((error: unknown) => {
        if (cancelled) return
        setStatus('error')
        setMessage(
          axios.isAxiosError(error) && error.response?.status === 400
            ? 'This verification link is invalid or has expired.'
            : 'Unable to verify your email right now. Please try again later.',
        )
      })

    return () => {
      cancelled = true
    }
  }, [missingRequest, token, userId, invitation, returnTo])

  return (
    <main className="flex min-h-screen items-center justify-center bg-slate-50 px-4 py-12">
      <section className="w-full max-w-md rounded-2xl border border-slate-200 bg-white p-8 text-center shadow-sm">
        <div className={`mx-auto flex h-14 w-14 items-center justify-center rounded-2xl ${status === 'error' ? 'bg-red-50 text-red-600' : status === 'success' ? 'bg-emerald-50 text-emerald-600' : 'bg-tint text-link'}`}>
          {status === 'error' ? <CircleAlert size={28} aria-hidden="true" /> : status === 'success' ? <CircleCheck size={28} aria-hidden="true" /> : <ClipboardList size={28} aria-hidden="true" />}
        </div>
        <h1 className="mt-6 text-2xl font-bold text-slate-900">
          {status === 'pending' ? 'Verifying email' : status === 'success' ? 'Email verified' : 'Verification unsuccessful'}
        </h1>
        <p role={status === 'error' ? 'alert' : 'status'} className="mt-3 text-sm leading-6 text-slate-600">{message}</p>
        {status === 'error' && (
          <Link to="/resend-verification" className="mt-6 block font-semibold text-link">
            Resend verification email
          </Link>
        )}
        {status !== 'pending' && (
          <Link to="/login" state={{ returnTo }} className="mt-6 inline-flex items-center gap-2 font-semibold text-link">
            Continue to sign in <ArrowRight size={17} aria-hidden="true" />
          </Link>
        )}
      </section>
    </main>
  )
}
