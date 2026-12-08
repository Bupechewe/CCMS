import { useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { ArrowRight, Building2, ClipboardList, KeyRound, MailPlus, MessageSquareText } from 'lucide-react'
import { Link, Navigate, useNavigate } from 'react-router'
import { useAuth } from '../stores/auth/useAuth'
import { LegalLinks } from '../components/LegalLinks'

export function PublicHomeLink() {
  return <Link to="/" className="inline-flex items-center gap-2 text-sm font-semibold text-link">
    <ClipboardList size={19} aria-hidden="true" /> CCMS home
  </Link>
}

export function PublicLandingPage() {
  usePageTitle('Complaint management')
  const { isAuthenticated } = useAuth()
  return <div className="min-h-screen bg-slate-50 text-slate-900">
    <header className="border-b border-slate-200 bg-white">
      <nav aria-label="Account navigation" className="mx-auto flex max-w-6xl items-center justify-between px-5 py-5 sm:px-8">
        <span className="flex items-center gap-2 font-bold"><ClipboardList size={22} className="text-link" aria-hidden="true" /> CCMS</span>
        <Link to={isAuthenticated ? '/dashboard' : '/login'} className="workspace-primary">
          {isAuthenticated ? 'Open workspace' : 'Sign in'}<ArrowRight size={16} aria-hidden="true" />
        </Link>
      </nav>
    </header>
    <main className="mx-auto max-w-6xl px-5 py-12 sm:px-8 sm:py-20">
      <div className="max-w-3xl pb-10 sm:pb-14">
        <h1 className="text-4xl font-bold tracking-tight sm:text-6xl">Complaint Management System</h1>
        <p className="mt-5 max-w-xl text-lg leading-8 text-slate-600">
          Create a workspace to manage complaints for your organization, or use an organization’s portal to submit and follow up on a complaint.
        </p>
      </div>
      <div className="grid gap-5 md:grid-cols-2">
        <section className="rounded-2xl border border-tint-border bg-tint p-6 sm:p-8">
          <Building2 className="mb-5 text-link" size={27} aria-hidden="true" />
          <h2 className="text-2xl font-semibold">For organizations</h2>
          <p className="mt-2 text-slate-700">Set up a complaint portal and invite your team to manage it.</p>
          <Link className="primary-button mt-5" to="/create-organization">Create an organization</Link>
          <Link className="workspace-link mt-5 flex w-fit" to="/accept-invitation"><MailPlus size={17} aria-hidden="true" /> Accept an invitation</Link>
        </section>
        <section className="rounded-2xl border border-slate-200 bg-white p-6 sm:p-8">
          <MessageSquareText className="mb-5 text-link" size={27} aria-hidden="true" />
          <h2 className="text-2xl font-semibold">For complainants</h2>
          <p className="mt-2 text-slate-700">Use the link or portal address provided by the organization you want to contact.</p>
          <Link className="primary-button mt-5" to="/submit-complaint">Submit a complaint</Link>
          <Link className="workspace-link mt-5 flex w-fit" to="/track"><KeyRound size={17} aria-hidden="true" /> Track a complaint</Link>
        </section>
      </div>
      <section className="mt-8 border-t border-slate-200 pt-6 text-sm leading-6 text-slate-600" aria-labelledby="public-privacy">
        <h2 id="public-privacy" className="font-semibold text-slate-900">Privacy and tracking</h2>
        <p className="mt-2 max-w-3xl">Each organization’s portal explains its submission options and what information it collects. Keep your tracking credential private. For help locating a portal, ask the organization for its link.</p>
      </section>
      <LegalLinks className="mt-8" />
    </main>
  </div>
}

export function CreateOrganizationEntryPage() {
  usePageTitle('Create an organization')
  const { isAuthenticated } = useAuth()
  if (isAuthenticated) return <Navigate to="/organizations/new" replace />
  const state = { returnTo: '/organizations/new' }

  return <main className="mx-auto max-w-xl px-5 py-12">
    <PublicHomeLink />
    <h1 className="mt-8 text-3xl font-bold">Create an organization</h1>
    <p className="mt-4 text-slate-600">Use a verified CCMS account to register your organization. Your account becomes its Owner when you create the workspace.</p>
    <div className="mt-6 flex flex-wrap gap-3">
      <Link className="primary-button" to="/register" state={state}>Create an account</Link>
      <Link className="workspace-secondary" to="/login" state={state}>Sign in</Link>
    </div>
    <LegalLinks className="mt-8" />
  </main>
}

function portalSlug(input: string) {
  const value = input.trim()
  const slugPattern = /^[a-z0-9]+(?:-[a-z0-9]+)*$/i
  if (slugPattern.test(value) && value.length <= 100) return value.toLowerCase()
  try {
    const url = new URL(value, window.location.origin)
    const match = /^\/public\/organizations\/([a-z0-9-]+)\/?$/i.exec(url.pathname)
    if (url.origin === window.location.origin && !url.username && !url.password &&
      match && match[1].length <= 100 && slugPattern.test(match[1])) return match[1].toLowerCase()
  } catch {
    return undefined
  }
  return undefined
}

export function ComplaintPortalEntryPage() {
  usePageTitle('Submit a complaint')
  const [address, setAddress] = useState('')
  const [invalid, setInvalid] = useState(false)
  const navigate = useNavigate()

  return <main className="mx-auto max-w-xl px-5 py-12">
    <PublicHomeLink />
    <h1 className="mt-8 text-3xl font-bold">Submit a complaint</h1>
    <p id="portal-help" className="my-4 text-slate-600">Enter the CCMS portal link or the portal address shared by the organization.</p>
    <form className="setup-form" onSubmit={(event) => {
      event.preventDefault()
      const slug = portalSlug(address)
      if (slug) void navigate(`/public/organizations/${encodeURIComponent(slug)}`)
      else setInvalid(true)
    }}>
      <label htmlFor="portal-address">Organization portal</label>
      <input id="portal-address" className="form-input" required maxLength={500} value={address}
        aria-describedby="portal-help" aria-invalid={invalid} autoCapitalize="none" spellCheck={false}
        onChange={(event) => { setAddress(event.target.value); setInvalid(false) }} />
      {invalid && <p role="alert" className="workspace-error">Enter an organization address or a CCMS portal link on this site.</p>}
      <button className="primary-button">Open complaint portal</button>
    </form>
    <Link className="workspace-link mt-5" to="/track">Track an existing complaint</Link>
    <LegalLinks className="mt-8" />
  </main>
}
