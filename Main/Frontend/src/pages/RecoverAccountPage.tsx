import { useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowLeft, ArrowRight } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { Link } from 'react-router'
import { z } from 'zod'
import { completeRecovery, startRecovery, type RecoveryStartRequest } from '../api/auth'
import { apiError, refusalMessage } from '../api/api-error'
import { AuthLayout, Field } from '../components/AuthLayout'
import { Button, ErrorReference, Message, usePageTitle } from '../components/ui'
import { emailCodeSchema, PASSWORD_HINT, passwordSchema } from '../config/password'

const email = z.string().trim().pipe(z.email('Enter a valid email address.'))

const startSchema = z.object({
  email,
  backupCode: z.string().trim().min(1, 'Enter one of your backup codes.').max(40, 'That is not a backup code.'),
  newEmail: email,
})

const completeSchema = z
  .object({
    emailCode: emailCodeSchema,
    newPassword: passwordSchema,
    confirmPassword: z.string().min(1, 'Confirm your new password.'),
  })
  .refine((values) => values.newPassword === values.confirmPassword, {
    message: 'Passwords do not match.',
    path: ['confirmPassword'],
  })

type Failure = { message: string; error: unknown }

function recoveryFailure(error: unknown): Failure {
  const fallback = apiError(error)?.status === 400
    ? 'Those details could not be confirmed. Check them, or start again.'
    : 'Unable to recover the account right now. Please try again.'
  return { message: refusalMessage(error, fallback), error }
}

function StartStep({ initial, onSent }: {
  initial?: RecoveryStartRequest
  onSent: (details: RecoveryStartRequest, message: string) => void
}) {
  const [failure, setFailure] = useState<Failure>()
  const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<RecoveryStartRequest>({
    resolver: zodResolver(startSchema),
    defaultValues: initial ?? { email: '', backupCode: '', newEmail: '' },
  })

  async function submit(values: RecoveryStartRequest) {
    setFailure(undefined)
    try {
      onSent(values, (await startRecovery(values)).message)
    } catch (error) {
      setFailure(recoveryFailure(error))
    }
  }

  return (
    <form className="page-enter space-y-5" onSubmit={handleSubmit(submit)} noValidate>
      <p className="text-sm font-semibold text-muted">Step 1 of 2</p>
      <Field id="recover-email" label="Email address on the account" type="email" autoComplete="email"
        error={errors.email?.message} {...register('email')} />
      <Field id="recover-backup-code" label="Backup code" autoComplete="off" autoCapitalize="characters" spellCheck={false}
        hint="One of the codes you saved from your account page. Each works once."
        error={errors.backupCode?.message} {...register('backupCode')} />
      <Field id="recover-new-email" label="New email address" type="email" autoComplete="email"
        hint="We send a 6-digit code here to confirm you can receive it."
        error={errors.newEmail?.message} {...register('newEmail')} />
      {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
      <Button type="submit" className="!w-full" busy={isSubmitting} busyLabel="Checking...">Send code to new email</Button>
    </form>
  )
}

function CompleteStep({ details, message, onBack, onDone }: {
  details: RecoveryStartRequest
  message: string
  onBack: () => void
  onDone: () => void
}) {
  const [failure, setFailure] = useState<Failure>()
  const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<z.infer<typeof completeSchema>>({
    resolver: zodResolver(completeSchema),
    defaultValues: { emailCode: '', newPassword: '', confirmPassword: '' },
  })

  async function submit(values: z.infer<typeof completeSchema>) {
    setFailure(undefined)
    try {
      await completeRecovery({ ...details, ...values })
      onDone()
    } catch (error) {
      setFailure(recoveryFailure(error))
    }
  }

  return (
    <form className="page-enter space-y-5" onSubmit={handleSubmit(submit)} noValidate>
      <p className="text-sm font-semibold text-muted">Step 2 of 2</p>
      <Message tone="info">{message}</Message>
      <Field id="recover-email-code" label="6-digit code" inputMode="numeric" autoComplete="one-time-code"
        error={errors.emailCode?.message} {...register('emailCode')} />
      <Field id="recover-password" label="New password" type="password" autoComplete="new-password"
        hint={PASSWORD_HINT} error={errors.newPassword?.message} {...register('newPassword')} />
      <Field id="recover-confirm-password" label="Confirm new password" type="password" autoComplete="new-password"
        error={errors.confirmPassword?.message} {...register('confirmPassword')} />
      {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
      <Button type="submit" className="!w-full" busy={isSubmitting} busyLabel="Recovering...">Recover account</Button>
      <button type="button" className="ui-link-button" onClick={onBack}>Change these details</button>
    </form>
  )
}

export default function RecoverAccountPage() {
  usePageTitle('Recover your account')
  const [details, setDetails] = useState<RecoveryStartRequest>()
  const [message, setMessage] = useState<string>()
  const [done, setDone] = useState(false)

  return (
    <AuthLayout title="Recover your account" description="For when you can no longer receive email at your account address.">
      {done ? (
        <div role="status" className="page-enter">
          <h2 className="text-xl font-semibold text-slate-900">Account recovered</h2>
          <p className="mt-3 text-sm leading-6 text-slate-600">
            Every device has been signed out. Sign in with your new email address and password.
          </p>
          <Link to="/login" className="mt-6 inline-flex items-center gap-2 font-semibold text-link">
            Continue to sign in
            <ArrowRight size={17} aria-hidden="true" />
          </Link>
        </div>
      ) : (
        <>
          {details && message
            ? <CompleteStep details={details} message={message} onBack={() => setMessage(undefined)} onDone={() => setDone(true)} />
            : <StartStep initial={details} onSent={(values, text) => { setDetails(values); setMessage(text) }} />}
          <p className="mt-5 text-xs text-muted">
            Without a backup code an account cannot be recovered, and platform administrators cannot change its email address.
          </p>
          <Link to="/login" className="mt-4 inline-flex items-center gap-2 text-sm text-slate-600 hover:text-link-hover">
            <ArrowLeft size={16} aria-hidden="true" />
            Back to sign in
          </Link>
        </>
      )}
    </AuthLayout>
  )
}
