import { useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import axios from 'axios'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowLeft, ArrowRight, ClipboardList, LockKeyhole } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, useSearchParams } from 'react-router'
import { z } from 'zod'
import '../config/validation'
import { resetPassword } from '../api/auth'

const schema = z
  .object({
    newPassword: z
      .string()
      .min(12, 'Use at least 12 characters.')
      .max(128, 'Use no more than 128 characters.')
      .regex(/[A-Z]/, 'Include an uppercase letter.')
      .regex(/[a-z]/, 'Include a lowercase letter.')
      .regex(/[0-9]/, 'Include a number.')
      .regex(/[^a-zA-Z0-9]/, 'Include a special character.'),
    confirmPassword: z.string().min(1, 'Confirm your new password.'),
  })
  .refine((values) => values.newPassword === values.confirmPassword, {
    message: 'Passwords do not match.',
    path: ['confirmPassword'],
  })

type FormValues = z.infer<typeof schema>

function getResetError(error: unknown): string {
  if (!axios.isAxiosError(error)) {
    return 'An unexpected error occurred. Please try again.'
  }

  switch (error.response?.status) {
    case 400:
      return 'This reset link is invalid or expired, or the new password was rejected. Request another link if necessary.'
    case 429:
      return 'Too many requests. Please try again later.'
    default:
      return error.response
        ? 'Unable to reset your password. Please try again.'
        : 'Unable to reach the server. Check that the API is running.'
  }
}

export default function ResetPasswordPage() {
  usePageTitle('Choose a new password')
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId')
  const token = searchParams.get('token')

  const [completed, setCompleted] = useState(false)
  const [serverError, setServerError] = useState<string | null>(null)

  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      newPassword: '',
      confirmPassword: '',
    },
  })

  async function onSubmit(values: FormValues) {
    if (!userId || !token) return

    setServerError(null)

    try {
      await resetPassword({
        userId,
        token,
        newPassword: values.newPassword,
        confirmPassword: values.confirmPassword,
      })

      setCompleted(true)
      // Remove the sensitive reset token from the browser address bar.
      window.history.replaceState(null, '', '/reset-password')
    } catch (error) {
      setServerError(getResetError(error))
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
            Set a new password
          </h1>
          <p className="mt-2 text-sm text-slate-600">
            Secure your existing CCMS account.
          </p>
        </div>

        <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
          {completed ? (
            <div role="status">
              <h2 className="text-xl font-semibold text-slate-900">
                Password updated
              </h2>
              <p className="mt-3 text-sm leading-6 text-slate-600">
                Your password has been reset successfully.
                You can now sign in with your new password.
              </p>
              <Link
                to="/login"
                className="mt-6 inline-flex items-center gap-2 font-semibold text-link"
              >
                Continue to sign in
                <ArrowRight size={17} aria-hidden="true" />
              </Link>
            </div>
          ) : !userId || !token ? (
            <div role="alert">
              <h2 className="text-xl font-semibold text-slate-900">
                Invalid recovery link
              </h2>
              <p className="mt-3 text-sm text-slate-600">
                This link is missing the information required to reset your password.
              </p>
              <Link
                to="/forgot-password"
                className="mt-6 inline-flex items-center gap-2 font-semibold text-link"
              >
                Request a new reset link
                <ArrowRight size={17} aria-hidden="true" />
              </Link>
            </div>
          ) : (
            <>
              <h2 className="text-xl font-semibold text-slate-900">
                Choose your new password
              </h2>
              <p className="mt-2 text-sm leading-6 text-slate-600">
                Use at least 12 characters, including uppercase and lowercase
                letters, a number, and a special character.
              </p>

              <form
                className="mt-6 space-y-5"
                onSubmit={handleSubmit(onSubmit)}
                noValidate
              >
                <div>
                  <label
                    htmlFor="new-password"
                    className="mb-2 block text-sm font-medium text-slate-700"
                  >
                    New password
                  </label>
                  <div className="relative">
                    <LockKeyhole
                      size={18}
                      aria-hidden="true"
                      className="pointer-events-none absolute left-3 top-3 text-slate-400"
                    />
                    <input
                      id="new-password"
                      type="password"
                      autoComplete="new-password"
                      aria-invalid={Boolean(errors.newPassword)}
                      aria-describedby={errors.newPassword ? 'new-password-error' : undefined}
                      className="w-full rounded-xl border border-slate-300 py-2.5 pl-10 pr-3 text-sm outline-none focus:border-accent focus:ring-2 focus:ring-ring"
                      {...register('newPassword')}
                    />
                  </div>
                  {errors.newPassword && (
                    <p id="new-password-error" role="alert" className="mt-2 text-xs text-red-600">
                      {errors.newPassword.message}
                    </p>
                  )}
                </div>

                <div>
                  <label
                    htmlFor="confirm-new-password"
                    className="mb-2 block text-sm font-medium text-slate-700"
                  >
                    Confirm new password
                  </label>
                  <div className="relative">
                    <LockKeyhole
                      size={18}
                      aria-hidden="true"
                      className="pointer-events-none absolute left-3 top-3 text-slate-400"
                    />
                    <input
                      id="confirm-new-password"
                      type="password"
                      autoComplete="new-password"
                      aria-invalid={Boolean(errors.confirmPassword)}
                      aria-describedby={errors.confirmPassword ? 'confirm-new-password-error' : undefined}
                      className="w-full rounded-xl border border-slate-300 py-2.5 pl-10 pr-3 text-sm outline-none focus:border-accent focus:ring-2 focus:ring-ring"
                      {...register('confirmPassword')}
                    />
                  </div>
                  {errors.confirmPassword && (
                    <p id="confirm-new-password-error" role="alert" className="mt-2 text-xs text-red-600">
                      {errors.confirmPassword.message}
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
                  {isSubmitting ? 'Updating password...' : 'Reset password'}
                  {!isSubmitting && <ArrowRight size={18} aria-hidden="true" />}
                </button>
              </form>

              <Link
                to="/login"
                className="mt-6 inline-flex items-center gap-2 text-sm text-slate-600 hover:text-link-hover"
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
