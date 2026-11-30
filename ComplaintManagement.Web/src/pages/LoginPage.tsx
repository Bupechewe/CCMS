import { useState } from 'react'
import axios from 'axios'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowRight, ClipboardList, LockKeyhole, Mail } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, Navigate, useLocation, useNavigate } from 'react-router'
import { z } from 'zod'
import { login } from '../api/auth'
import { useAuth } from '../auth/useAuth'
import { entryDestination, rememberRegistrationDestination } from '../auth/entry-continuation'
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
      return 'Please verify your email address before signing in.'
    case 423:
      return 'Your account is temporarily locked. Please try again later.'
    case 429:
      return 'Too many attempts. Please try again later.'
    default:
      return error.response
        ? 'Sign-in failed. Please try again.'
        : 'Unable to reach the server. Check that the API is running.'
  }
}

export default function LoginPage({ embedded = false }: { embedded?: boolean }) {
  const [serverError, setServerError] = useState<string | null>(null)
  const navigate = useNavigate()
  const locationState = useLocation().state as { returnTo?: unknown; from?: unknown } | null
  const requestedReturn = locationState?.returnTo ?? locationState?.from
  const returnTo = typeof requestedReturn === 'string' &&
    (entryDestination(requestedReturn) || /^\/public\/(organizations\/[a-z0-9-]+|complaints\/CMP-[a-f0-9]+\/track\?mode=registered)$/i.test(requestedReturn) ||
      /^\/(dashboard|account|my-complaints|complaints(?:\/\d+)?|notifications|reports|organizations\/new|settings(?:\/(?:configuration|workflows|setup))?)(?:\?[^#]*)?$/.test(requestedReturn))
    ? requestedReturn : '/dashboard'
  const { isAuthenticated, signIn } = useAuth()


  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: {
      email: '',
      password: '',
    },
  })

  async function onSubmit(values: LoginFormValues) {
    setServerError(null)

    try {
      const response = await login(values)
      signIn(response)
      rememberRegistrationDestination(undefined)
      if (!embedded) void navigate(returnTo, { replace: true })
    } catch (error) {
      setServerError(getLoginError(error))
    }
  }

  if (isAuthenticated && !embedded) {
    return <Navigate to={returnTo} replace />
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-slate-50 px-4 py-12 sm:px-6">
      <div className="w-full max-w-md">
        <div className="mb-8 text-center">
          <div className="mb-5"><PublicHomeLink /></div>
          <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-indigo-600 text-white shadow-lg shadow-indigo-200">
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
                      className="w-full rounded-xl border border-slate-300 bg-white py-2.5 pl-10 pr-3 text-sm text-slate-900 outline-none focus:border-indigo-500 focus:ring-2 focus:ring-indigo-100"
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
                      className="text-xs font-semibold text-indigo-700 hover:text-indigo-800"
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
                      className="w-full rounded-xl border border-slate-300 bg-white py-2.5 pl-10 pr-3 text-sm text-slate-900 outline-none focus:border-indigo-500 focus:ring-2 focus:ring-indigo-100"
                      {...register('password')}
                    />
                  </div>
                  {errors.password && (
                    <p id="password-error" role="alert" className="mt-2 text-xs text-red-600">
                      {errors.password.message}
                    </p>
                  )}
                </div>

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
                  className="flex w-full items-center justify-center gap-2 rounded-xl bg-indigo-600 px-4 py-3 text-sm font-semibold text-white transition-colors hover:bg-indigo-700 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-indigo-600 disabled:cursor-wait disabled:opacity-60"
                >
                  {isSubmitting ? 'Signing in...' : 'Sign in'}
                  {!isSubmitting && <ArrowRight size={18} aria-hidden="true" />}
                </button>
              </form>

              <p className="mt-6 text-center text-sm">
                <Link to="/resend-verification" className="font-semibold text-indigo-700 hover:text-indigo-800">
                  Resend verification email
                </Link>
              </p>
              <p className="mt-3 text-center text-sm text-slate-600">
                New to CCMS?{' '}
                <Link to="/register" state={{ returnTo: entryDestination(returnTo) }} className="font-semibold text-indigo-700 hover:text-indigo-800">
                  Create an account
                </Link>
              </p>
            </>
          }
        </section>

        <p className="mt-6 text-center text-xs text-slate-500">
          Complaint Management System{import.meta.env.DEV ? ' · Development environment' : ''}
        </p>
      </div>
    </main>
  )
}
