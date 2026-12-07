import { ArrowLeft, CircleAlert, LockKeyhole, SearchX } from 'lucide-react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { Link } from 'react-router'

export type ErrorKind = 'not-found' | 'access-denied' | 'general-error'

interface Props {
  kind?: ErrorKind
  title?: string
  message?: string
}

export default function ErrorPage({
  kind = 'general-error',
  title,
  message,
}: Props) {
  usePageTitle(title ?? (kind === 'not-found' ? 'Page not found' : kind === 'access-denied' ? 'Access denied' : 'Something went wrong'))
  const content = {
    'not-found': {
      icon: SearchX,
      defaultTitle: 'Page not found',
      defaultMessage: 'The requested page does not exist or is no longer available.',
    },
    'access-denied': {
      icon: LockKeyhole,
      defaultTitle: 'Access denied',
      defaultMessage: 'Your account or organization role does not allow access to this page.',
    },
    'general-error': {
      icon: CircleAlert,
      defaultTitle: 'Something went wrong',
      defaultMessage: 'The page could not be loaded. Please try again or return to the dashboard.',
    },
  }[kind]

  const Icon = content.icon

  return (
    <main className="flex min-h-[60vh] items-center justify-center px-4 py-12">
      <section className="w-full max-w-lg rounded-2xl border border-slate-200 bg-white p-8 text-center shadow-sm">
        <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-red-50 text-red-700">
          <Icon size={28} aria-hidden="true" />
        </div>
        <h1 className="mt-5 text-2xl font-bold text-slate-900">{title ?? content.defaultTitle}</h1>
        <p className="mt-3 text-sm leading-6 text-slate-600">{message ?? content.defaultMessage}</p>
        <Link to="/dashboard" className="primary-button mt-6"><ArrowLeft size={17} aria-hidden="true" />Return to dashboard</Link>
      </section>
    </main>
  )
}
