import { ArrowLeft, CircleAlert, LockKeyhole, LogIn, SearchX, ServerCrash } from 'lucide-react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { ErrorReference } from '../components/ui/ErrorReference'
import { Link } from 'react-router'

export type ErrorKind = 'not-found' | 'access-denied' | 'general-error' | 'server-error' | 'session-expired'

interface Props {
  kind?: ErrorKind
  title?: string
  message?: string
  reference?: string
  /** Set on a page of its own. Inside the application frame there is already a main landmark. */
  standalone?: boolean
}

export default function ErrorPage({
  kind = 'general-error',
  title,
  message,
  reference,
  standalone = false,
}: Props) {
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
    'server-error': {
      icon: ServerCrash,
      defaultTitle: 'The server had a problem',
      defaultMessage: 'Your work is safe. Wait a moment, then reload the page.',
    },
    'session-expired': {
      icon: LogIn,
      defaultTitle: 'Your session has ended',
      defaultMessage: 'For your security you were signed out. Sign in again to continue where you left off.',
    },
    'general-error': {
      icon: CircleAlert,
      defaultTitle: 'Something went wrong',
      defaultMessage: 'The page could not be loaded. Please try again or return to the dashboard.',
    },
  }[kind]

  const Icon = content.icon
  usePageTitle(title ?? content.defaultTitle)
  const reloadable = kind === 'general-error' || kind === 'server-error'
  const Page = standalone ? 'main' : 'div'

  return (
    <Page className="flex min-h-[60vh] items-center justify-center px-4 py-12">
      <section className="w-full max-w-lg rounded-2xl border border-slate-200 bg-white p-8 text-center shadow-sm">
        <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-red-50 text-red-700">
          <Icon size={28} aria-hidden="true" />
        </div>
        <h1 className="mt-5 text-2xl font-bold text-slate-900">{title ?? content.defaultTitle}</h1>
        <p className="mt-3 text-sm leading-6 text-slate-600">{message ?? content.defaultMessage}</p>
        <ErrorReference value={reference} />
        <div className="mt-6 flex flex-wrap justify-center gap-3">
          {kind === 'session-expired'
            ? <Link to="/login" className="primary-button"><LogIn size={17} aria-hidden="true" />Sign in</Link>
            : <Link to="/dashboard" className="primary-button"><ArrowLeft size={17} aria-hidden="true" />Return to dashboard</Link>}
          {reloadable && <button type="button" className="workspace-secondary" onClick={() => window.location.reload()}>Reload page</button>}
        </div>
      </section>
    </Page>
  )
}
