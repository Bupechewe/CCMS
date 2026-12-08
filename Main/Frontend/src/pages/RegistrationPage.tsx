import { useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import axios from 'axios'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowLeft, ArrowRight, ClipboardList, LockKeyhole, Mail, UserRound } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, Navigate, useLocation } from 'react-router'
import { z } from 'zod'
import '../config/validation'
import { useAuth } from '../stores/auth/useAuth'
import { entryDestination, getPendingInvitation, rememberRegistrationDestination } from '../features/auth/entry-continuation'
import { PublicHomeLink } from './PublicEntryPages'
import { register as registerAccount, type RegisterResponse } from '../api/auth'

const registrationSchema = z
  .object({
    fullName: z.string().trim().min(1, 'Enter your full name.').max(200, 'Use no more than 200 characters.'),
    email: z.email('Enter a valid email address.').max(320, 'Use no more than 320 characters.'),
    password: z
      .string()
      .min(12, 'Use at least 12 characters.')
      .max(128, 'Use no more than 128 characters.')
      .regex(/[A-Z]/, 'Include an uppercase letter.')
      .regex(/[a-z]/, 'Include a lowercase letter.')
      .regex(/[0-9]/, 'Include a number.')
      .regex(/[^a-zA-Z0-9]/, 'Include a special character.'),
    confirmPassword: z.string().min(1, 'Confirm your password.'),
  })
  .refine((values) => values.password === values.confirmPassword, {
    message: 'Passwords do not match.',
    path: ['confirmPassword'],
  })

type RegistrationFormValues = z.infer<typeof registrationSchema>

function getRegistrationError(error: unknown): string {
  if (!axios.isAxiosError(error)) return 'An unexpected error occurred. Please try again.'

  if (error.response?.status === 429) return 'Too many requests. Please try again later.'

  if (error.response?.status === 503 && error.response.data?.code === 'verification_email_unavailable') {
    return 'Your account was created, but the verification email could not be sent. Use “Resend verification email” to request another link.'
  }

  if (error.response?.status === 400) {
    const data = error.response.data as { message?: string } | undefined
    return data?.message ?? 'Registration could not be completed. Check your information and try again.'
  }

  return error.response
    ? 'Registration failed. Please try again.'
    : 'Unable to reach the server. Check that the API is running.'
}

export default function RegistrationPage() {
  usePageTitle('Create an account')
  const { isAuthenticated } = useAuth()
  const location = useLocation()
  const returnTo = entryDestination((location.state as { returnTo?: unknown } | null)?.returnTo)
  const [invitationToken] = useState(() => returnTo === '/accept-invitation' ? getPendingInvitation() : '')
  const continuation = { returnTo }
  const [registration, setRegistration] = useState<RegisterResponse | null>(null)
  const [serverError, setServerError] = useState<string | null>(null)

  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<RegistrationFormValues>({
    resolver: zodResolver(registrationSchema),
    defaultValues: { fullName: '', email: '', password: '', confirmPassword: '' },
  })

  async function onSubmit(values: RegistrationFormValues) {
    setServerError(null)
    rememberRegistrationDestination(returnTo)

    try {
      const response = await registerAccount({
        fullName: values.fullName.trim(),
        email: values.email.trim(),
        password: values.password,
        confirmPassword: values.confirmPassword,
        continueTo: returnTo,
        invitationToken: invitationToken || undefined,
      })
      setRegistration(response)
    } catch (error) {
      setServerError(getRegistrationError(error))
    }
  }

  if (isAuthenticated) return <Navigate to={returnTo ?? '/dashboard'} replace />
  if (returnTo === '/accept-invitation' && !invitationToken) return <Navigate to="/accept-invitation" replace />

  return (
    <main className="flex min-h-screen items-center justify-center bg-slate-50 px-4 py-12 sm:px-6">
      <div className="w-full max-w-lg">
        <div className="mb-8 text-center">
          <div className="mb-5"><PublicHomeLink /></div>
          <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-primary text-white shadow-lg shadow-ring">
            <ClipboardList size={28} aria-hidden="true" />
          </div>
          <h1 className="mt-6 text-3xl font-bold tracking-tight text-slate-900">Create your CCMS account</h1>
          <p className="mt-2 text-sm text-slate-600">{invitationToken ? 'Use the email address that received your invitation.' :
            returnTo === '/organizations/new' ? 'Verify your email before creating your organization.' :
              'Use your account to submit and track complaints.'}</p>
        </div>

        <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
          {registration ? (
            <div role="status">
              <h2 className="text-xl font-semibold text-slate-900">Verify your email</h2>
              <p className="mt-3 text-sm leading-6 text-slate-600">
                An account has been created for <strong className="text-slate-800">{registration.email}</strong>. {registration.message}
              </p>
              <div className="mt-6 flex flex-wrap gap-4 text-sm font-semibold text-link">
                <Link to="/login" state={continuation} className="inline-flex items-center gap-2">
                  Continue to sign in <ArrowRight size={17} aria-hidden="true" />
                </Link>
                <Link to="/resend-verification">Resend verification email</Link>
              </div>
            </div>
          ) : (
            <>
              <h2 className="text-xl font-semibold text-slate-900">Registration</h2>
              <p className="mt-1 text-sm text-slate-500">Use a strong password to protect your account.</p>

              <form className="mt-7 space-y-5" onSubmit={handleSubmit(onSubmit)} noValidate>
                <Field label="Full name" htmlFor="registration-name" error={errors.fullName?.message}>
                  <div className="relative">
                    <UserRound size={18} aria-hidden="true" className="pointer-events-none absolute left-3 top-3 text-slate-400" />
                    <input id="registration-name" type="text" autoComplete="name" className="form-input pl-10" aria-invalid={Boolean(errors.fullName)} {...register('fullName')} />
                  </div>
                </Field>

                <Field label="Email address" htmlFor="registration-email" error={errors.email?.message}>
                  <div className="relative">
                    <Mail size={18} aria-hidden="true" className="pointer-events-none absolute left-3 top-3 text-slate-400" />
                    <input id="registration-email" type="email" autoComplete="email" placeholder="you@example.com" className="form-input pl-10" aria-invalid={Boolean(errors.email)} {...register('email')} />
                  </div>
                </Field>

                <Field label="Password" htmlFor="registration-password" error={errors.password?.message}>
                  <div className="relative">
                    <LockKeyhole size={18} aria-hidden="true" className="pointer-events-none absolute left-3 top-3 text-slate-400" />
                    <input id="registration-password" type="password" autoComplete="new-password" className="form-input pl-10" aria-invalid={Boolean(errors.password)} {...register('password')} />
                  </div>
                </Field>

                <Field label="Confirm password" htmlFor="registration-confirm-password" error={errors.confirmPassword?.message}>
                  <div className="relative">
                    <LockKeyhole size={18} aria-hidden="true" className="pointer-events-none absolute left-3 top-3 text-slate-400" />
                    <input id="registration-confirm-password" type="password" autoComplete="new-password" className="form-input pl-10" aria-invalid={Boolean(errors.confirmPassword)} {...register('confirmPassword')} />
                  </div>
                </Field>

                {serverError && <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700">{serverError}</div>}

                <button type="submit" disabled={isSubmitting} className="primary-button w-full">
                  {isSubmitting ? 'Creating account...' : 'Create account'}
                  {!isSubmitting && <ArrowRight size={18} aria-hidden="true" />}
                </button>

                <div className="flex flex-wrap gap-4 text-sm">
                  <Link to="/login" state={continuation} className="inline-flex items-center gap-2 font-medium text-slate-600 hover:text-link-hover">
                    <ArrowLeft size={16} aria-hidden="true" /> Already have an account? Sign in
                  </Link>
                  <Link to="/resend-verification" className="font-semibold text-link">Resend verification email</Link>
                </div>
              </form>
            </>
          )}
        </section>
      </div>
    </main>
  )
}

function Field({ label, htmlFor, error, children }: { label: string; htmlFor: string; error?: string; children: React.ReactNode }) {
  return (
    <div>
      <label htmlFor={htmlFor} className="mb-2 block text-sm font-medium text-slate-700">{label}</label>
      {children}
      {error && <p role="alert" className="mt-2 text-xs text-red-600">{error}</p>}
    </div>
  )
}
