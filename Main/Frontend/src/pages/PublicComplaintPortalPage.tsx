import { useEffect, useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import axios from 'axios'
import { ArrowRight, ClipboardList, Mail, ShieldCheck, UserRound } from 'lucide-react'
import { Link, useNavigate, useParams } from 'react-router'
import { useAuth } from '../stores/auth/useAuth'
import { PublicHomeLink } from './PublicEntryPages'
import {
  getPublicCategories,
  getPublicDepartments,
  getPublicSubmissionOptions,
  submitPublicComplaint,
  type PublicListItem,
  type PublicSubmissionOptions,
  type SubmissionMode,
} from '../api/public-complaints'
import { rememberSubmission } from '../api/submission-receipt'
import { ErrorReference } from '../components/ui/ErrorReference'
import { apiError } from '../api/api-error'
import { LegalLinks } from '../components/LegalLinks'
import { TermsCheckbox } from '../components/TermsCheckbox'

export default function PublicComplaintPortalPage() {
  const { slug = '' } = useParams()
  return <PublicComplaintForm key={slug} slug={slug} />
}

function PublicComplaintForm({ slug }: { slug: string }) {
  usePageTitle('Submit a complaint')
  const navigate = useNavigate()
  const { isAuthenticated } = useAuth()
  const [options, setOptions] = useState<PublicSubmissionOptions | null>(null)
  const [categories, setCategories] = useState<PublicListItem[]>([])
  const [departments, setDepartments] = useState<PublicListItem[]>([])
  const [configurationError, setConfigurationError] = useState<string | null>(null)
  const [serverError, setServerError] = useState<string | null>(null)
  const [failure, setFailure] = useState<unknown>()
  const [submitting, setSubmitting] = useState(false)
  const [subject, setSubject] = useState('')
  const [description, setDescription] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [departmentId, setDepartmentId] = useState('')
  const [guestName, setGuestName] = useState('')
  const [guestEmail, setGuestEmail] = useState('')
  const [submissionMode, setSubmissionMode] = useState<SubmissionMode | null>(null)
  const [attempted, setAttempted] = useState(false)
  const [agreed, setAgreed] = useState(false)
  const enabled: SubmissionMode[] = []
  if (isAuthenticated && options?.allowRegisteredSubmissions) enabled.push('registered')
  if (options?.allowGuestSubmissions) enabled.push('guest')
  if (options?.allowAnonymousSubmissions) enabled.push('anonymous')
  if (!isAuthenticated && options?.allowRegisteredSubmissions) enabled.push('registered')
  const mode = submissionMode && enabled.includes(submissionMode) ? submissionMode : enabled[0]
  const isRegistered = mode === 'registered'

  useEffect(() => {
    let active = true

    Promise.all([getPublicCategories(slug), getPublicDepartments(slug), getPublicSubmissionOptions(slug)])
      .then(([categoryResult, departmentResult, submissionOptions]) => {
        if (!active) return
        setCategories(categoryResult.items)
        setDepartments(departmentResult.items)
        setOptions(submissionOptions)
      })
      .catch((error: unknown) => {
        if (!active) return
        setConfigurationError(
          axios.isAxiosError(error) && error.response?.status === 404
            ? 'This complaint portal is unavailable or inactive.'
            : 'Unable to load this complaint portal. Please try again later.',
        )
      })

    return () => { active = false }
  }, [slug])

  async function submit() {
    if (!mode || !options) return
    setServerError(null)
    setFailure(undefined)
    setSubmitting(true)

    try {
      const result = await submitPublicComplaint(slug, {
        subject: subject.trim(),
        description: description.trim(),
        categoryId: categoryId ? Number(categoryId) : null,
        departmentId: departmentId ? Number(departmentId) : null,
        ...(mode === 'guest' ? { guestName: guestName.trim(), guestEmail: guestEmail.trim() } : {}),
        acceptedTerms: options.termsVersion,
      }, mode)
      rememberSubmission(result, mode)

      void navigate(`/public/complaints/${encodeURIComponent(result.reference)}/confirmation`)
    } catch (error) {
      setFailure(error)
      if (apiError(error)?.code === 'terms_changed') {
        setAgreed(false)
        void getPublicSubmissionOptions(slug).then(setOptions, () => undefined)
        setServerError('The terms changed while you were writing. Read them, tick the box again and resubmit.')
      } else if (axios.isAxiosError(error) && error.response?.status === 400) {
        const data = error.response.data as { message?: string } | undefined
        setServerError(data?.message ?? 'Please review the complaint information.')
      } else if (axios.isAxiosError(error) && error.response?.status === 429) {
        setServerError('Too many submission attempts. Please wait before trying again.')
      } else if (axios.isAxiosError(error) && error.response?.status === 403) {
        setServerError('Public submission is not available through this organization portal.')
      } else {
        setServerError('The complaint could not be submitted. Please try again.')
      }
    } finally {
      setSubmitting(false)
    }
  }

  if (configurationError) {
    return <main className="mx-auto max-w-2xl px-4 py-16">
      <div role="alert" className="rounded-2xl border border-red-200 bg-red-50 p-6 text-red-700">
        <h1 className="text-xl font-semibold">Portal unavailable</h1>
        <p className="mt-2 text-sm">{configurationError}</p>
      </div>
      <Link className="workspace-link mt-4" to="/track">Track an existing complaint</Link>
    </main>
  }

  if (!options) {
    // The same frame as the loaded page, so that nothing jumps when the form arrives.
    return <main className="min-h-screen bg-slate-50 px-4 py-10 sm:px-6"><div className="mx-auto max-w-3xl"><p role="status">Loading complaint portal...</p></div></main>
  }

  const canSubmit = Boolean(mode) && (!isRegistered || isAuthenticated)
  // Missing or invalid fields, in page order. Shown after the first submit attempt; the first one gets focus.
  const errors: Array<[id: string, message: string]> = []
  if (mode === 'guest') {
    if (!guestName.trim()) errors.push(['guest-name', 'Enter your name.'])
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(guestEmail.trim())) errors.push(['guest-email', 'Enter a valid email address.'])
  }
  if (!subject.trim()) errors.push(['subject', 'Enter a subject.'])
  if (!description.trim()) errors.push(['description', 'Describe what happened.'])
  if (!agreed) errors.push(['accept-terms', 'Accept the terms to submit your complaint.'])
  const errorFor = (id: string) => attempted ? errors.find(([field]) => field === id)?.[1] : undefined

  function trySubmit() {
    if (errors.length > 0) {
      setAttempted(true)
      document.getElementById(errors[0][0])?.focus()
      return
    }
    void submit()
  }

  return (
    <main className="min-h-screen bg-slate-50 px-4 py-10 sm:px-6">
      <div className="mx-auto max-w-3xl">
        <header className="mb-8 text-center">
          <div className="mb-5"><PublicHomeLink /></div>
          <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-primary text-white"><ClipboardList size={28} aria-hidden="true" /></div>
          <h1 className="mt-5 text-3xl font-bold tracking-tight text-slate-900">Submit a complaint</h1>
          <p className="mt-2 text-sm text-slate-600">Submit a complaint to {options.name}. Keep your complaint reference for tracking.</p>
          {options.description && <p className="mt-3 whitespace-pre-line break-words text-sm text-slate-700">{options.description}</p>}
          <div className="mt-3 flex flex-wrap justify-center gap-x-5 gap-y-2">
            <Link className="workspace-link" to="/track">Track a complaint</Link>
            {options.allowRegisteredSubmissions && !isAuthenticated && <Link className="workspace-link" to="/login"
              state={{ returnTo: `/public/organizations/${encodeURIComponent(slug)}` }}>Sign in</Link>}
            {options.website && <a className="workspace-link" href={options.website}>Organization website</a>}
            {options.publicContactEmail && <a className="workspace-link" href={`mailto:${encodeURIComponent(options.publicContactEmail).replace('%40', '@')}`}>Contact the organization</a>}
          </div>
        </header>

        <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
          <div className="mb-6 rounded-xl border border-tint-border bg-tint p-4 text-sm text-primary">
            <div className="flex items-start gap-3"><ShieldCheck size={19} className="mt-0.5" aria-hidden="true" /><p>Share only the information the organization needs to investigate your complaint.</p></div>
          </div>

          <div className="mb-6 flex flex-wrap gap-2" aria-label="Submission type">
            {enabled.map((choice) => {
              const Icon = choice === 'registered' ? Mail : choice === 'guest' ? UserRound : ShieldCheck
              const label = choice === 'registered' ? 'Registered account' : choice === 'guest' ? 'Guest' : 'Anonymous'
              return <button key={choice} type="button" aria-pressed={choice === mode} disabled={submitting}
                onClick={() => setSubmissionMode(choice)}
                className={`rounded-lg border px-4 py-2 text-sm font-semibold ${choice === mode ? 'border-accent bg-tint text-link' : 'border-slate-200 text-slate-700'}`}>
                <Icon size={16} className="mr-2 inline" aria-hidden="true" />{label}
              </button>
            })}
          </div>

          {mode === 'anonymous' && <div className="mb-6 rounded-xl border border-slate-200 p-4 text-sm text-slate-700">
            <h2 className="mb-2 font-semibold">Anonymous reporting privacy</h2>
            <p>The organization receives your complaint, replies and evidence. This form collects no account or contact details. Text, files and their metadata can reveal your identity, and infrastructure logs can contain network information.</p>
            <p className="mt-2">The organization retains complaint content for {options.anonymousRetentionDays} days from submission. Operational and audit records may remain. Save the reference and tracking credential to read replies and respond.</p>
          </div>}

          {mode === 'guest' && (
            <div className="mb-6 grid gap-4 sm:grid-cols-2">
              <p className="text-sm text-slate-600 sm:col-span-2">The organization receives your name and email to investigate and contact you. Save your reference and tracking credential to return to the complaint.</p>
              <div><label htmlFor="guest-name" className="mb-2 block text-sm font-medium text-slate-700">Your name</label><input id="guest-name" value={guestName} onChange={(event) => setGuestName(event.target.value)} autoComplete="name" maxLength={200} className="form-input" aria-invalid={errorFor('guest-name') ? true : undefined} aria-describedby={errorFor('guest-name') ? 'guest-name-error' : undefined} />{errorFor('guest-name') && <p id="guest-name-error" role="alert" className="field-error">{errorFor('guest-name')}</p>}</div>
              <div><label htmlFor="guest-email" className="mb-2 block text-sm font-medium text-slate-700">Email address</label><input id="guest-email" type="email" value={guestEmail} onChange={(event) => setGuestEmail(event.target.value)} autoComplete="email" maxLength={320} className="form-input" aria-invalid={errorFor('guest-email') ? true : undefined} aria-describedby={errorFor('guest-email') ? 'guest-email-error' : undefined} />{errorFor('guest-email') && <p id="guest-email-error" role="alert" className="field-error">{errorFor('guest-email')}</p>}</div>
            </div>
          )}

          {isRegistered && !isAuthenticated && (
            <p className="mb-6 text-sm text-slate-600">
              Use a verified account to manage your complaints. If you are new to CCMS,{' '}
              <Link to="/register" state={{ returnTo: `/public/organizations/${encodeURIComponent(slug)}` }} className="workspace-link">create an account</Link>.
            </p>
          )}

          <div className="grid gap-5">
            <div><label htmlFor="subject" className="mb-2 block text-sm font-medium text-slate-700">Subject</label><input id="subject" value={subject} onChange={(event) => setSubject(event.target.value)} maxLength={200} className="form-input" aria-invalid={errorFor('subject') ? true : undefined} aria-describedby={errorFor('subject') ? 'subject-error' : undefined} />{errorFor('subject') && <p id="subject-error" role="alert" className="field-error">{errorFor('subject')}</p>}<p className="mt-1 text-xs text-slate-500">{subject.length}/200 characters</p></div>
            <div><label htmlFor="description" className="mb-2 block text-sm font-medium text-slate-700">Description</label><textarea id="description" value={description} onChange={(event) => setDescription(event.target.value)} maxLength={5000} className="form-input min-h-36" aria-invalid={errorFor('description') ? true : undefined} aria-describedby={errorFor('description') ? 'description-error' : undefined} />{errorFor('description') && <p id="description-error" role="alert" className="field-error">{errorFor('description')}</p>}<p className="mt-1 text-xs text-slate-500">{description.length}/5000 characters</p></div>
            <div className="grid gap-4 sm:grid-cols-2">
              <div><label htmlFor="category" className="mb-2 block text-sm font-medium text-slate-700">Category</label><select id="category" value={categoryId} onChange={(event) => setCategoryId(event.target.value)} className="form-input"><option value="">Not specified</option>{categories.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></div>
              <div><label htmlFor="department" className="mb-2 block text-sm font-medium text-slate-700">Department</label><select id="department" value={departmentId} onChange={(event) => setDepartmentId(event.target.value)} className="form-input"><option value="">Not specified</option>{departments.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></div>
            </div>
          </div>

          <div className="mt-5">
            <TermsCheckbox id="accept-terms" slug={slug} checked={agreed} error={errorFor('accept-terms')}
              onChange={(event) => setAgreed(event.target.checked)} />
          </div>

          {serverError && <div role="alert" className="mt-5 rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700">{serverError}<ErrorReference error={failure} /></div>}
          <button type="button" onClick={trySubmit} disabled={!canSubmit || submitting} className="primary-button mt-6 w-full sm:w-auto">{submitting ? 'Submitting...' : 'Submit complaint'} {!submitting && <ArrowRight size={17} aria-hidden="true" />}</button>
        </section>
        <LegalLinks slug={slug} className="mt-6" />
      </div>
    </main>
  )
}
