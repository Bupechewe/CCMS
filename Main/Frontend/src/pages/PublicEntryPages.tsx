import { useEffect, useState, type CSSProperties, type ReactNode } from 'react'
import '../styles/landing.css'
import { usePageTitle } from '../components/ui/usePageTitle'
import {
  ArrowRight, Bell, Building2, Check, ClipboardList, EyeOff, FileSpreadsheet, KeyRound, Lock, MailPlus,
  MessageSquareText, ShieldCheck, Timer, Users,
} from 'lucide-react'
import { Link, Navigate, useNavigate } from 'react-router'
import { useAuth } from '../stores/auth/useAuth'
import { LegalLinks } from '../components/LegalLinks'

export function PublicHomeLink() {
  return <Link to="/" className="inline-flex items-center gap-2 text-sm font-semibold text-link">
    <ClipboardList size={19} aria-hidden="true" /> CCMS home
  </Link>
}

const description = 'CCMS helps organizations receive, assign and resolve complaints, and lets people submit a complaint and follow it with a private tracking credential.'

/** Sets the page's meta description while the page is shown. */
function usePageDescription(text: string) {
  useEffect(() => {
    const tag = document.querySelector('meta[name="description"]')
    const previous = tag?.getAttribute('content') ?? null
    tag?.setAttribute('content', text)
    return () => { if (previous !== null) tag?.setAttribute('content', previous) }
  }, [text])
}

const steps = [
  { title: 'Submit', text: 'Describe the problem on the organization’s portal. Attach files if they help.' },
  { title: 'Keep your reference', text: 'You get a reference. Without an account you also get a private credential to come back with.' },
  { title: 'The organization works on it', text: 'A handler is assigned, replies and moves the complaint through its stages.' },
  { title: 'Follow up until resolved', text: 'Check progress and replies any time, until the complaint is resolved and closed.' },
]

const audiences = [
  { icon: MessageSquareText, title: 'Complainants', text: 'Report a problem to an organization and follow what happens next.', to: '/submit-complaint', action: 'Find an organization’s portal' },
  { icon: Building2, title: 'Organizations', text: 'Set up a portal, invite your team and keep every complaint in one place.', to: '/create-organization', action: 'Set up your organization' },
  { icon: Users, title: 'Handlers', text: 'Work the complaints assigned to you, reply, and update the status as you go.', to: '/accept-invitation', action: 'Join with an invitation' },
]

const features = [
  { icon: EyeOff, title: 'Anonymous reporting', text: 'Where an organization allows it, you can submit without giving your name.' },
  { icon: KeyRound, title: 'Tracking with a private credential', text: 'Follow your complaint without an account, using the credential you were given.' },
  { icon: Timer, title: 'Deadlines and escalation', text: 'Organizations set response deadlines and are alerted when one is at risk.' },
  { icon: Bell, title: 'Notifications', text: 'In-app and email updates when a complaint changes or needs attention.' },
  { icon: FileSpreadsheet, title: 'Reports and exports', text: 'Analytics for the organization, with CSV, Excel and PDF exports for those allowed to export.' },
]

const trust = [
  { icon: Lock, title: 'Organizations are kept separate', text: 'Each organization’s complaints, members and settings are visible only to its own people.' },
  { icon: EyeOff, title: 'What anonymous means', text: 'An anonymous complaint is submitted without your name or email. You are not asked to sign in.' },
  { icon: KeyRound, title: 'Keep your credential private', text: 'Anyone who has your tracking credential can follow your complaint, and it cannot be shown again.' },
  { icon: ShieldCheck, title: 'Platform administrators cannot read complaints', text: 'They manage accounts and organizations. They never see complaint titles, descriptions or messages.' },
]

function Reveal({ index = 0, className = '', children }: { index?: number; className?: string; children: ReactNode }) {
  return <div className={`landing-rise ${className}`.trim()} style={{ '--rise': index } as CSSProperties}>{children}</div>
}

function ComplaintPreview() {
  const timeline = [
    { label: 'Submitted', done: true }, { label: 'Received by the team', done: true },
    { label: 'In review', done: true, current: true }, { label: 'Resolved', done: false },
  ]
  return <div role="img" aria-label="Illustration of a complaint card with a status and a timeline" className="mx-auto w-full max-w-sm rounded-2xl border border-tint-border bg-white p-5 shadow-[0_14px_34px_rgb(18_33_46/0.12)]">
    <div className="flex items-start justify-between gap-3" aria-hidden="true">
      <div><p className="text-xs font-semibold uppercase tracking-wide text-muted">Sample complaint</p><p className="mt-1 font-bold text-primary">Broken lights in the car park</p></div>
      <span className="ui-badge">In review</span>
    </div>
    <ul className="mt-5 grid gap-4" aria-hidden="true">
      {timeline.map((item, index) => <li key={item.label} className="relative flex items-center gap-3 pl-0">
        {index < timeline.length - 1 && <span className="landing-step-line" />}
        <span className={`relative z-10 flex h-6 w-6 items-center justify-center rounded-full border-2 ${item.done ? 'border-success bg-success text-white' : 'border-tint-border bg-white'}`}>
          {item.done && <Check size={14} strokeWidth={3} />}
        </span>
        <span className={`text-sm ${item.current ? 'font-bold text-primary' : item.done ? 'text-ink' : 'text-muted'}`}>{item.label}</span>
      </li>)}
    </ul>
    <div className="mt-5 flex items-center gap-2 rounded-lg bg-surface px-3 py-2 text-xs text-muted" aria-hidden="true">
      <KeyRound size={15} /> Tracked with a private credential
    </div>
  </div>
}

export function PublicLandingPage() {
  usePageTitle('Complaint management')
  usePageDescription(description)
  const { isAuthenticated } = useAuth()
  return <div className="min-h-screen bg-surface text-ink">
    <header className="border-b border-line bg-white">
      <nav aria-label="Account navigation" className="mx-auto flex max-w-6xl items-center justify-between px-5 py-4 sm:px-8">
        <span className="flex items-center gap-2 font-bold"><ClipboardList size={22} className="text-link" aria-hidden="true" /> CCMS</span>
        <Link to={isAuthenticated ? '/dashboard' : '/login'} className="workspace-primary">
          {isAuthenticated ? 'Open workspace' : 'Sign in'}<ArrowRight size={16} aria-hidden="true" />
        </Link>
      </nav>
    </header>
    <main>
      <section className="landing-hero-glow border-b border-line" aria-labelledby="landing-title">
        <div className="mx-auto grid max-w-6xl items-center gap-10 px-5 py-12 sm:px-8 sm:py-20 lg:grid-cols-[1.1fr_0.9fr]">
          <div>
            <Reveal><p className="text-sm font-semibold uppercase tracking-wide text-link">Complaint Management System</p></Reveal>
            <Reveal index={1}><h1 id="landing-title" className="mt-3 text-4xl font-bold tracking-tight text-primary sm:text-5xl">Every complaint heard, tracked and resolved.</h1></Reveal>
            <Reveal index={2}><p className="mt-5 max-w-xl text-lg leading-8 text-muted">Organizations receive and resolve complaints in one place. People who complain can follow progress with a private credential.</p></Reveal>
            <Reveal index={3} className="mt-7 flex flex-wrap gap-3">
              <Link className="primary-button" to="/create-organization">Create an organization</Link>
              <Link className="workspace-secondary" to="/submit-complaint">Submit a complaint</Link>
            </Reveal>
            <Reveal index={4}><Link className="workspace-link mt-5 flex min-h-11 w-fit items-center" to="/track"><KeyRound size={17} aria-hidden="true" /> Track a complaint</Link></Reveal>
          </div>
          <Reveal index={3}><ComplaintPreview /></Reveal>
        </div>
      </section>

      <div className="mx-auto max-w-6xl px-5 py-12 sm:px-8 sm:py-16">
        <div className="grid gap-5 md:grid-cols-2">
          <Reveal index={1}><section className="h-full rounded-2xl border border-tint-border bg-tint p-6 sm:p-8">
            <Building2 className="mb-5 text-link" size={27} aria-hidden="true" />
            <h2 className="text-2xl font-semibold">For organizations</h2>
            <p className="mt-2 text-ink">Set up a complaint portal and invite your team to manage it.</p>
            <div className="mt-5 flex flex-wrap items-center gap-x-6 gap-y-2">
              <Link className="primary-button" to="/create-organization">Create an organization</Link>
              <Link className="workspace-link min-h-11" to="/accept-invitation"><MailPlus size={17} aria-hidden="true" /> Accept an invitation</Link>
            </div>
          </section></Reveal>
          <Reveal index={2}><section className="h-full rounded-2xl border border-line bg-white p-6 sm:p-8">
            <MessageSquareText className="mb-5 text-link" size={27} aria-hidden="true" />
            <h2 className="text-2xl font-semibold">For complainants</h2>
            <p className="mt-2 text-ink">Use the link or portal address provided by the organization you want to contact.</p>
            <div className="mt-5 flex flex-wrap items-center gap-x-6 gap-y-2">
              <Link className="primary-button" to="/submit-complaint">Submit a complaint</Link>
              <Link className="workspace-link min-h-11" to="/track"><KeyRound size={17} aria-hidden="true" /> Track a complaint</Link>
            </div>
          </section></Reveal>
        </div>

        <section className="mt-16" aria-labelledby="how-it-works">
          <h2 id="how-it-works" className="text-2xl font-bold text-primary sm:text-3xl">How it works</h2>
          <ol className="mt-6 grid gap-4 [grid-template-columns:repeat(auto-fit,minmax(min(100%,13rem),1fr))]">
            {steps.map((step, index) => <li key={step.title}><Reveal index={index} className="h-full"><div className="h-full rounded-2xl border border-line bg-white p-5">
              <span className="flex h-8 w-8 items-center justify-center rounded-full bg-tint text-sm font-bold text-primary" aria-hidden="true">{index + 1}</span>
              <h3 className="mt-3 font-bold text-primary">{step.title}</h3>
              <p className="mt-1 text-sm leading-6 text-muted">{step.text}</p>
            </div></Reveal></li>)}
          </ol>
        </section>

        <section className="mt-16" aria-labelledby="who-for">
          <h2 id="who-for" className="text-2xl font-bold text-primary sm:text-3xl">Who it’s for</h2>
          <div className="mt-6 grid gap-4 [grid-template-columns:repeat(auto-fit,minmax(min(100%,16rem),1fr))]">
            {audiences.map(({ icon: Icon, title, text, to, action }, index) => <Reveal key={title} index={index} className="h-full">
              <section className="flex h-full flex-col rounded-2xl border border-line bg-white p-6">
                <Icon className="text-link" size={24} aria-hidden="true" />
                <h3 className="mt-3 text-lg font-bold text-primary">{title}</h3>
                <p className="mt-1 flex-1 text-sm leading-6 text-muted">{text}</p>
                <Link className="workspace-link mt-4 flex min-h-11 w-fit items-center" to={to}>{action}<ArrowRight size={16} aria-hidden="true" /></Link>
              </section>
            </Reveal>)}
          </div>
        </section>

        <section className="mt-16" aria-labelledby="features">
          <h2 id="features" className="text-2xl font-bold text-primary sm:text-3xl">What you can do</h2>
          <ul className="mt-6 grid gap-4 [grid-template-columns:repeat(auto-fit,minmax(min(100%,11.5rem),1fr))]">
            {features.map(({ icon: Icon, title, text }, index) => <li key={title}><Reveal index={index} className="h-full"><div className="h-full rounded-2xl border border-line bg-white p-5">
              <span className="flex h-10 w-10 items-center justify-center rounded-xl bg-tint text-link"><Icon size={21} aria-hidden="true" /></span>
              <h3 className="mt-3 font-bold text-primary">{title}</h3>
              <p className="mt-1 text-sm leading-6 text-muted">{text}</p>
            </div></Reveal></li>)}
          </ul>
        </section>

        <section className="mt-16 rounded-2xl border border-tint-border bg-tint p-6 sm:p-8" aria-labelledby="public-privacy">
          <h2 id="public-privacy" className="text-2xl font-bold text-primary sm:text-3xl">Privacy and trust</h2>
          <ul className="mt-6 grid gap-5 [grid-template-columns:repeat(auto-fit,minmax(min(100%,13rem),1fr))]">
            {trust.map(({ icon: Icon, title, text }) => <li key={title} className="flex gap-3">
              <Icon className="mt-0.5 shrink-0 text-link" size={22} aria-hidden="true" />
              <div><h3 className="font-bold text-primary">{title}</h3><p className="mt-1 text-sm leading-6 text-ink">{text}</p></div>
            </li>)}
          </ul>
          <p className="mt-6 text-sm text-ink">Read the <Link className="font-semibold text-link underline" to="/legal/privacy">privacy page</Link> and the <Link className="font-semibold text-link underline" to="/legal/terms">terms</Link>. Each organization’s portal also explains what it collects.</p>
        </section>

        <section className="mt-16 rounded-2xl bg-primary p-8 text-center text-white sm:p-12" aria-labelledby="closing">
          <h2 id="closing" className="text-2xl font-bold sm:text-3xl">Ready to get started?</h2>
          <p className="mx-auto mt-2 max-w-xl text-[#dbe8f1]">Set up your organization’s portal, or report a problem to an organization that uses CCMS.</p>
          <div className="mt-6 flex flex-wrap justify-center gap-3">
            <Link className="inline-flex min-h-11 items-center justify-center rounded-[var(--radius-control)] bg-white px-5 font-semibold text-primary hover:bg-tint" to="/create-organization">Create an organization</Link>
            <Link className="inline-flex min-h-11 items-center justify-center rounded-[var(--radius-control)] border border-white/60 px-5 font-semibold text-white hover:bg-white/10" to="/submit-complaint">Submit a complaint</Link>
          </div>
        </section>
        <LegalLinks className="mt-10" />
      </div>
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
