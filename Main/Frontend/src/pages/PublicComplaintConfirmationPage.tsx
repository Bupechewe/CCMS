import { ArrowRight, CircleCheck, KeyRound } from 'lucide-react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { ReferenceCode } from '../components/ui/ReferenceCode'
import { Link, useParams } from 'react-router'
import { readSubmission } from '../api/submission-receipt'
import { LegalLinks } from '../components/LegalLinks'

export default function PublicComplaintConfirmationPage() {
  usePageTitle('Complaint received')
  const { reference } = useParams()
  const receipt = readSubmission(reference)
  const result = receipt?.result

  if (!result || result.reference !== reference) {
    return (
      <main className="mx-auto max-w-xl px-4 py-16">
        <section role="alert" className="rounded-2xl border border-amber-200 bg-amber-50 p-6 text-amber-900">
          <h1 className="text-xl font-semibold">Confirmation unavailable</h1>
          <p className="mt-2 text-sm">Submission confirmation is only shown after the backend successfully creates a complaint.</p>
        </section>
      </main>
    )
  }

  const guestToken = result.guestAccessToken

  return (
    <main className="flex min-h-screen flex-col items-center justify-center bg-slate-50 px-4 py-12">
      <section className="w-full max-w-xl rounded-2xl border border-slate-200 bg-white p-6 text-center shadow-sm sm:p-8">
        <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-emerald-50 text-emerald-700"><CircleCheck size={28} aria-hidden="true" /></div>
        <h1 className="mt-5 text-2xl font-bold text-slate-900">Complaint submitted</h1>
        <p className="mt-2 text-sm leading-6 text-slate-600">Save your complaint reference and any tracking credential securely.</p>

        <dl className="mt-6 grid gap-4 rounded-xl bg-slate-50 p-5 text-left sm:grid-cols-2">
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Public reference</dt><dd className="mt-1 break-all font-semibold text-slate-900"><ReferenceCode reference={result.reference} full /></dd></div>
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Submitted</dt><dd className="mt-1 text-sm text-slate-800">{new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(result.submittedAt))}</dd></div>
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Organization</dt><dd className="mt-1 text-sm text-slate-800">{result.organization}</dd></div>
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Current status</dt><dd className="mt-1 text-sm text-slate-800">Submitted</dd></div>
        </dl>

        {guestToken && (
          <div role="alert" className="mt-5 rounded-xl border border-amber-200 bg-amber-50 p-4 text-left text-sm text-amber-900">
            <div className="flex items-start gap-3"><KeyRound size={18} className="mt-0.5 shrink-0" aria-hidden="true" /><div><p className="font-semibold">{receipt.mode === 'anonymous' ? 'Anonymous tracking credential' : 'Guest tracking credential'}</p><p className="mt-1 break-all">{guestToken}</p><p className="mt-2 text-xs">This secret is required for tracking and expires at {result.guestAccessExpiresAt ? new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(result.guestAccessExpiresAt)) : 'the recorded expiry time'}. The public reference alone does not grant access.</p></div></div>
          </div>
        )}

        <Link to={`/public/complaints/${encodeURIComponent(result.reference)}/track${guestToken ? (receipt.mode === 'anonymous' ? '?mode=anonymous' : '') : '?mode=registered'}`} className="primary-button mt-6">
          Track complaint <ArrowRight size={17} aria-hidden="true" />
        </Link>
      </section>
      <LegalLinks className="mt-6" />
    </main>
  )
}
