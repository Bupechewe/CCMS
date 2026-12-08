import { useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import axios from 'axios'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowLeft, ArrowRight, ClipboardList, Mail } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, useNavigate } from 'react-router'
import { z } from 'zod'
import '../config/validation'
import { forgotPassword, resendVerification } from '../api/auth'

const schema = z.object({
  email: z.email('Enter a valid email address.'),
})

type FormValues = z.infer<typeof schema>

export default function ForgotPasswordPage({ verification = false }: { verification?: boolean }) {
  usePageTitle(verification ? 'Resend verification email' : 'Reset your password')
  const [confirmation, setConfirmation] = useState<string | null>(null)
  const [serverError, setServerError] = useState<string | null>(null)
  const navigate = useNavigate()

  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { email: '' },
  })

  async function onSubmit(values: FormValues) {
    setServerError(null)

    try {
      const email = values.email.trim()
      if (verification) {
        setConfirmation((await resendVerification(email)).message)
      } else {
        const { message } = await forgotPassword({ email })
        void navigate('/reset-password', { state: { email, message } })
      }
    } catch (error) {
      if (axios.isAxiosError(error) && error.response?.status === 429) {
        setServerError('Too many requests. Please try again later.')
      } else {
        setServerError(
          'Unable to submit your request right now. Please try again later.',
        )
      }
    }
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-slate-50 px-4 py-12">
      <div className="w-full max-w-md">
        <div className="mb-8 text-center">
          <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-primary text-white">
            <ClipboardList size={28} aria-hidden="true" />
          </div>
          <h1 className="mt-6 text-3xl font-bold text-slate-900">
            {verification ? 'Resend verification email' : 'Reset your password'}
          </h1>
          <p className="mt-2 text-sm text-slate-600">
            {verification ? 'Get a new link to verify your CCMS account.' : 'Recover access to your existing CCMS account.'}
          </p>
        </div>

        <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
          {confirmation ? (
            <div role="status">
              <h2 className="text-xl font-semibold text-slate-900">
                Check your email
              </h2>
              <p className="mt-3 text-sm leading-6 text-slate-600">
                {confirmation}
              </p>
              <p className="mt-3 text-sm text-slate-500">
                If you receive a link, it expires after 24 hours.
              </p>
              <Link
                to="/login"
                className="mt-6 inline-flex items-center gap-2 text-sm font-semibold text-link hover:text-link-hover"
              >
                <ArrowLeft size={16} aria-hidden="true" />
                Return to sign in
              </Link>
            </div>
          ) : (
            <>
              <h2 className="text-xl font-semibold text-slate-900">
                {verification ? 'Request a verification link' : 'Forgot your password?'}
              </h2>
              <p className="mt-2 text-sm leading-6 text-slate-600">
                {verification ? 'Enter the email address you used to register.' : 'Enter your registered email address and we will email you a 6-digit code.'}
              </p>

              <form
                className="mt-6 space-y-5"
                onSubmit={handleSubmit(onSubmit)}
                noValidate
              >
                <div>
                  <label
                    htmlFor="recovery-email"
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
                      id="recovery-email"
                      type="email"
                      autoComplete="email"
                      placeholder="you@example.com"
                      aria-invalid={Boolean(errors.email)}
                      aria-describedby={errors.email ? 'recovery-email-error' : undefined}
                      className="w-full rounded-xl border border-slate-300 bg-white py-2.5 pl-10 pr-3 text-sm text-slate-900 outline-none focus:border-accent focus:ring-2 focus:ring-ring"
                      {...register('email')}
                    />
                  </div>
                  {errors.email && (
                    <p
                      id="recovery-email-error"
                      role="alert"
                      className="mt-2 text-xs text-red-600"
                    >
                      {errors.email.message}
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
                  className="flex w-full items-center justify-center gap-2 rounded-xl bg-primary px-4 py-3 text-sm font-semibold text-white hover:bg-primary-hover disabled:cursor-wait disabled:opacity-60"
                >
                  {isSubmitting ? 'Sending request...' : verification ? 'Send verification link' : 'Send reset code'}
                  {!isSubmitting && <ArrowRight size={18} aria-hidden="true" />}
                </button>
              </form>

              {!verification && (
                <p className="mt-5 text-sm">
                  <Link to="/recover" className="font-semibold text-link hover:text-link-hover">
                    Cannot receive email? Use a backup code
                  </Link>
                </p>
              )}

              <Link
                to="/login"
                className="mt-6 inline-flex items-center gap-2 text-sm font-medium text-slate-600 hover:text-link-hover"
              >
                <ArrowLeft size={16} aria-hidden="true" />
                Back to sign in
              </Link>
            </>
          )}
        </section>
      </div>
    </main>
  )
}
