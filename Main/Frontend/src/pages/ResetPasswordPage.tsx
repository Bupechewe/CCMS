import { useEffect, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowLeft, ArrowRight } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link, useLocation } from 'react-router'
import { z } from 'zod'
import { forgotPassword, resetPassword } from '../api/auth'
import { apiError, refusalMessage } from '../api/api-error'
import { AuthLayout, Field } from '../components/AuthLayout'
import { Button, ErrorReference, Message, usePageTitle } from '../components/ui'
import { emailCodeSchema, PASSWORD_HINT, passwordSchema } from '../config/password'

const schema = z
  .object({
    email: z.string().trim().pipe(z.email('Enter a valid email address.')),
    code: emailCodeSchema,
    newPassword: passwordSchema,
    confirmPassword: z.string().min(1, 'Confirm your new password.'),
  })
  .refine((values) => values.newPassword === values.confirmPassword, {
    message: 'Passwords do not match.',
    path: ['confirmPassword'],
  })

type FormValues = z.infer<typeof schema>

/** The server accepts one code request a minute for an account. */
const RESEND_SECONDS = 60

export default function ResetPasswordPage() {
  usePageTitle('Choose a new password')
  const arrived = useLocation().state as { email?: unknown; message?: unknown } | null
  const sentMessage = typeof arrived?.message === 'string' ? arrived.message : undefined
  const [completed, setCompleted] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()
  const [notice, setNotice] = useState(sentMessage)
  const [wait, setWait] = useState(sentMessage ? RESEND_SECONDS : 0)
  const [resending, setResending] = useState(false)

  useEffect(() => {
    if (wait <= 0) return
    const timer = window.setTimeout(() => setWait(wait - 1), 1000)
    return () => window.clearTimeout(timer)
  }, [wait])

  const { register, handleSubmit, trigger, getValues, formState: { errors, isSubmitting } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      email: typeof arrived?.email === 'string' ? arrived.email : '',
      code: '', newPassword: '', confirmPassword: '',
    },
  })

  async function onSubmit(values: FormValues) {
    setFailure(undefined)
    try {
      await resetPassword(values)
      setCompleted(true)
    } catch (error) {
      const message = apiError(error)?.status === 400
        ? refusalMessage(error, 'That code is not correct or has expired. Request a new code.')
        : refusalMessage(error, 'Unable to reset your password. Please try again.')
      setFailure({ message, error })
    }
  }

  async function sendAnotherCode() {
    if (!await trigger('email', { shouldFocus: true })) return
    setFailure(undefined)
    setResending(true)
    try {
      const result = await forgotPassword({ email: getValues('email').trim() })
      setNotice(result.message)
      setWait(RESEND_SECONDS)
    } catch (error) {
      setFailure({ message: refusalMessage(error, 'Unable to send a code right now.'), error })
    } finally {
      setResending(false)
    }
  }

  return (
    <AuthLayout title="Set a new password" description="Use the 6-digit code we emailed to you.">
      {completed ? (
        <div role="status" className="page-enter">
          <h2 className="text-xl font-semibold text-slate-900">Password updated</h2>
          <p className="mt-3 text-sm leading-6 text-slate-600">
            Your password has been reset and every device has been signed out. Sign in with your new password.
          </p>
          <Link to="/login" className="mt-6 inline-flex items-center gap-2 font-semibold text-link">
            Continue to sign in
            <ArrowRight size={17} aria-hidden="true" />
          </Link>
        </div>
      ) : (
        <>
          {notice && <Message tone="info">{notice} A code works for 20 minutes.</Message>}
          <form className="mt-4 space-y-5" onSubmit={handleSubmit(onSubmit)} noValidate>
            <Field id="reset-email" label="Email address" type="email" autoComplete="email"
              error={errors.email?.message} {...register('email')} />
            <Field id="reset-code" label="6-digit code" inputMode="numeric" autoComplete="one-time-code"
              error={errors.code?.message} {...register('code')} />
            <Field id="new-password" label="New password" type="password" autoComplete="new-password"
              hint={PASSWORD_HINT} error={errors.newPassword?.message} {...register('newPassword')} />
            <Field id="confirm-new-password" label="Confirm new password" type="password" autoComplete="new-password"
              error={errors.confirmPassword?.message} {...register('confirmPassword')} />
            {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
            <Button type="submit" className="!w-full" busy={isSubmitting} busyLabel="Updating password...">
              Reset password
            </Button>
          </form>
          <div className="mt-5 flex flex-wrap items-center justify-between gap-3">
            <button type="button" className="ui-link-button disabled:cursor-not-allowed disabled:opacity-60"
              disabled={wait > 0 || resending} onClick={() => void sendAnotherCode()}>
              {wait > 0 ? `Send a new code in ${wait}s` : resending ? 'Sending...' : 'Send a new code'}
            </button>
            <Link to="/login" className="inline-flex items-center gap-2 text-sm text-slate-600 hover:text-link-hover">
              <ArrowLeft size={16} aria-hidden="true" />
              Back to sign in
            </Link>
          </div>
        </>
      )}
    </AuthLayout>
  )
}
