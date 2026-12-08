import { useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import axios from 'axios'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowRight, ClipboardList, LockKeyhole, Mail } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, Navigate, useLocation, useNavigate } from 'react-router'
import { z } from 'zod'
import '../config/validation'
import { login } from '../api/auth'
import { apiError, refusalMessage } from '../api/api-error'
import { cancelAccountDeletion } from '../api/account-deletion'
import { LegalLinks } from '../components/LegalLinks'
import { takeAccountNotice } from '../components/account-notice'
import { useAuth } from '../stores/auth/useAuth'
import { entryDestination, rememberRegistrationDestination } from '../features/auth/entry-continuation'
import { returnDestination } from '../features/auth/return-destination'
import { PublicHomeLink } from './PublicEntryPages'

const loginSchema = z.object({
  email: z.email('Enter a valid email address.'),
  password: z.string().min(1, 'Enter your password.'),
})

type LoginFormValues = z.infer<typeof loginSchema>

function getLoginError(error: unknown): string {
  if (!axios.isAxiosError(error)) {
    return 'An unexpected error occurred. Please try again.'
  }

  switch (error.response?.status) {
    case 400:
      return 'Please check the information you entered.'
    case 401:
      return 'Incorrect email or password.'
    case 403:
      return apiError(error)?.code === 'account_suspended'
        ? apiError(error)?.message ?? 'This account is suspended. Contact a platform administrator.'
        : 'Please verify your email address before signing in.'
    case 423:
      // The server says how long the lock lasts.
      return apiError(error)?.message ?? 'Your account is temporarily locked. Please try again later.'
    case 429:
      return 'Too many attempts. Please try again later.'
    default:
      return error.response
        ? 'Sign-in failed. Please try again.'
        : 'Unable to reach the server. Check that the API is running.'
  }
}

export default function LoginPage({ embedded = false }: { embedded?: boolean }) {
  usePageTitle(embedded ? undefined : 'Sign in')
  const [serverError, setServerError] = useState<string | null>(null)
  const [accountNotice, setAccountNotice] = useState(takeAccountNotice)
  const [deletionPending, setDeletionPending] = useState<string | null>(null)
  const [cancelling, setCancelling] = useState(false)
  const [sessionEnded] = useState(() => {
    try {
      const ended = sessionStorage.getItem('ccms.sessionExpired') === '1'
      sessionStorage.removeItem('ccms.sessionExpired')
      return ended
    } catch { return false }
  })
  const navigate = useNavigate()
  const locationState = useLocation().state as { returnTo?: unknown; from?: unknown } | null
  const requestedReturn = locationState?.returnTo ?? locationState?.from
  const returnTo = returnDestination(requestedReturn)
  const { isAuthenticated, signIn } = useAuth()


  const {
    register,
    handleSubmit,
    getValues,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: {
      email: '',
      password: '',
    },
  })

  async function enter(values: LoginFormValues) {
    const response = await login(values)
    signIn(response)
    rememberRegistrationDestination(undefined)
    if (!embedded) void navigate(returnTo, { replace: true })
  }

  async function onSubmit(values: LoginFormValues) {
    setServerError(null)
    setDeletionPending(null)
    setAccountNotice(null)

    try {
      await enter(values)
    } catch (error) {
      // Only somebody who knows the password is told that the account is waiting to be deleted.
      if (apiError(error)?.code === 'deletion_pending')
        setDeletionPending(refusalMessage(error, 'This account is waiting to be deleted.'))
      else setServerError(getLoginError(error))
    }
  }

  async function keepAccount() {
    const values = getValues()
    setCancelling(true)
    setServerError(null)
    try {
      await cancelAccountDeletion(values.email, values.password)
      setDeletionPending(null)
      setAccountNotice('Your account is no longer going to be deleted.')
      await enter(values)
    } catch (error) {
      setServerError(getLoginError(error))
    } finally {
      setCancelling(false)
    }
  }

  if (isAuthenticated && !embedded) {
    return <Navigate to={returnTo} replace />
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-slate-50 px-4 py-12 sm:px-6">
      <div className="page-enter w-full max-w-md">
        <div className="mb-8 text-center">
          <div className="mb-5"><PublicHomeLink /></div>
          <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-primary text-white shadow-lg shadow-ring">
            <ClipboardList size={28} aria-hidden="true" />
          </div>
          <h1 className="mt-6 text-3xl font-bold tracking-tight text-slate-900">
            Welcome to CCMS
          </h1>
          <p className="mt-2 text-sm text-slate-600">
            Sign in to your complaint management account.
          </p>
        </div>

        <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
          {
            <>
              <h2 className="text-xl font-semibold text-slate-900">
                Sign in
              </h2>
              <p className="mt-1 text-sm text-slate-500">
                Enter your registered email and password.
              </p>

              <form
                className="mt-7 space-y-5"
                onSubmit={handleSubmit(onSubmit)}
                noValidate
              >
                <div>
                  <label
                    htmlFor="login-email"
                    className="mb-2 block text-sm font-medium text-slate-700"
                  >
                    Email address
                  </label>
                  <div className="relative">
                    <Mail
                      size={18}
                      aria-hidden="true"
                      className="pointer-events-none absolute left-3 top-3 text-slate-400"
                    />
                    <input
                      id="login-email"
                      type="email"
                      autoComplete="email"
                      aria-invalid={Boolean(errors.email)}
                      aria-describedby={errors.email ? 'email-error' : undefined}
                      placeholder="you@example.com"
                      className="w-full rounded-xl border border-slate-300 bg-white py-2.5 pl-10 pr-3 text-sm text-slate-900 outline-none focus:border-accent focus:ring-2 focus:ring-ring"
                      {...register('email')}
                    />
                  </div>
                  {errors.email && (
                    <p id="email-error" role="alert" className="mt-2 text-xs text-red-600">
                      {errors.email.message}
                    </p>
                  )}
                </div>

                <div>
                  <div className="mb-2 flex items-center justify-between gap-3">
                    <label
                      htmlFor="login-password"
                      className="block text-sm font-medium text-slate-700"
                    >
                      Password
                    </label>
                    <Link
                      to="/forgot-password"
                      className="text-xs font-semibold text-link hover:text-link-hover"
                    >
                      Forgot password?
                    </Link>
                  </div>
                  <div className="relative">
                    <LockKeyhole
                      size={18}
                      aria-hidden="true"
                      className="pointer-events-none absolute left-3 top-3 text-slate-400"
                    />
                    <input
                      id="login-password"
                      type="password"
                      autoComplete="current-password"
                      aria-invalid={Boolean(errors.password)}
                      aria-describedby={errors.password ? 'password-error' : undefined}
                      className="w-full rounded-xl border border-slate-300 bg-white py-2.5 pl-10 pr-3 text-sm text-slate-900 outline-none focus:border-accent focus:ring-2 focus:ring-ring"
                      {...register('password')}
                    />
                  </div>
                  {errors.password && (
                    <p id="password-error" role="alert" className="mt-2 text-xs text-red-600">
                      {errors.password.message}
                    </p>
                  )}
                </div>

                {sessionEnded && !serverError && (
                  <p role="status" className="rounded-xl border border-sky-200 bg-sky-50 p-3 text-sm text-sky-900">
                    Your session ended, so you were signed out. Sign in again to continue.
                  </p>
                )}

                {accountNotice && !serverError && (
                  <p role="status" className="rounded-xl border border-sky-200 bg-sky-50 p-3 text-sm text-sky-900">
                    {accountNotice}
                  </p>
                )}

                {deletionPending && (
                  <div className="space-y-3 rounded-xl border border-amber-200 bg-amber-50 p-3 text-sm text-amber-900">
                    <p role="alert">{deletionPending}</p>
                    <button type="button" className="workspace-secondary" disabled={cancelling}
                      onClick={() => void keepAccount()}>
                      {cancelling ? 'Cancelling deletion...' : 'Cancel deletion and sign in'}
                    </button>
                  </div>
                )}

                {serverError && (
                  <div
                    role="alert"
                    className="rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700"
                  >
                    {serverError}
                  </div>
                )}

                <button
                  type="submit"
                  disabled={isSubmitting}
                  className="flex w-full items-center justify-center gap-2 rounded-xl bg-primary px-4 py-3 text-sm font-semibold text-white transition-colors hover:bg-primary-hover focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-wait disabled:opacity-60"
                >
                  {isSubmitting ? 'Signing in...' : 'Sign in'}
                  {!isSubmitting && <ArrowRight size={18} aria-hidden="true" />}
                </button>
              </form>

              <p className="mt-6 text-center text-sm">
                <Link to="/recover" className="font-semibold text-link hover:text-link-hover">
                  Recover with a backup code
                </Link>
              </p>
              <p className="mt-3 text-center text-sm">
                <Link to="/resend-verification" className="font-semibold text-link hover:text-link-hover">
                  Resend verification email
                </Link>
              </p>
              <p className="mt-3 text-center text-sm text-slate-600">
                New to CCMS?{' '}
                <Link to="/register" state={{ returnTo: entryDestination(returnTo) }} className="font-semibold text-link hover:text-link-hover">
                  Create an account
                </Link>
              </p>
            </>
          }
        </section>

        <p className="mt-6 text-center text-xs text-slate-500">
          Complaint Management System{import.meta.env.DEV ? ' · Development environment' : ''}
        </p>
        {!embedded && <LegalLinks />}
      </div>
    </main>
  )
}
