import { useEffect, useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import { ArrowRight } from 'lucide-react'
import { Link } from 'react-router'
import { acceptInvitation, previewInvitation } from '../api/organization-admin'
import { getPendingInvitation, rememberInvitation } from '../features/auth/entry-continuation'
import { useAuth } from '../stores/auth/useAuth'
import { getWorkspaceRole, workspaceRoleLabel } from '../stores/organizations/workspaceRoles'
import LoginPage from './LoginPage'
import { PublicHomeLink } from './PublicEntryPages'
import { LegalLinks } from '../components/LegalLinks'

function invitationToken(input: string) {
  const value = input.trim()
  if (!value.includes('#')) return value
  try {
    const url = new URL(value, window.location.origin)
    if (url.origin !== window.location.origin || url.pathname !== '/accept-invitation') return ''
    return new URLSearchParams(url.hash.slice(1)).get('token') ?? ''
  } catch {
    return ''
  }
}

export default function AcceptInvitationPage() {
  usePageTitle('Accept invitation')
  const { user, isAuthenticated, signOut } = useAuth()
  const queryClient = useQueryClient()
  const [token, setToken] = useState(() => new URLSearchParams(window.location.hash.slice(1)).get('token') ?? getPendingInvitation())
  const [input, setInput] = useState('')
  const [attempt, setAttempt] = useState(0)
  const [signingIn, setSigningIn] = useState(false)
  const [accepting, setAccepting] = useState(false)
  const [acceptError, setAcceptError] = useState<string>()
  const [review, setReview] = useState<{
    token: string
    userId?: number
    attempt: number
    details?: Awaited<ReturnType<typeof previewInvitation>>
    error?: string
  }>()
  const [result, setResult] = useState<Awaited<ReturnType<typeof acceptInvitation>>>()
  const userId = user?.id
  const current = token && review?.token === token && review.userId === userId && review.attempt === attempt ? review : undefined

  useEffect(() => {
    if (!token) return
    if (window.location.hash) {
      rememberInvitation(token)
      window.history.replaceState(window.history.state, '', '/accept-invitation')
    }

    const controller = new AbortController()
    void previewInvitation(token, controller.signal).then((details) => {
      if (controller.signal.aborted) return
      rememberInvitation(token, details.expiresAt)
      setReview({ token, userId, attempt, details })
    }).catch((error: unknown) => {
      if (controller.signal.aborted) return
      const status = axios.isAxiosError(error) ? error.response?.status : undefined
      if (status === 404 || status === 400) rememberInvitation('')
      setReview({ token, userId, attempt, error: status === 404 || status === 400
        ? 'This invitation is invalid, expired, revoked, or already used.'
        : 'Unable to check the invitation. Try again.' })
    })
    return () => controller.abort()
  }, [token, userId, attempt])

  async function accept() {
    if (current?.details?.matchesAccount !== true || accepting) return
    setAccepting(true)
    setAcceptError(undefined)
    try {
      const response = await acceptInvitation(token)
      setResult(response)
      setToken('')
      rememberInvitation('')
      await queryClient.invalidateQueries({ queryKey: ['organizations'] })
    } catch (caught) {
      const status = axios.isAxiosError(caught) ? caught.response?.status : undefined
      setAcceptError(status === 400 ? 'This invitation is invalid, expired, or was sent to a different account.'
        : status === 409 ? 'This invitation was used or your account already belongs to the organization.'
          : 'Unable to accept the invitation right now.')
    } finally {
      setAccepting(false)
    }
  }

  if (signingIn && !isAuthenticated) return <LoginPage embedded />

  return <main className="mx-auto max-w-xl px-5 py-12">
    <PublicHomeLink />
    <section className="mt-6 rounded-2xl border border-slate-200 bg-white p-6 sm:p-8">
      <h1 className="text-2xl font-bold text-slate-900">Organization invitation</h1>
      {result ? (
        <div role="status" className="mt-5">
          <p>{result.message}</p>
          <Link to={`/dashboard?organization=${result.organizationId}`} className="primary-button mt-5">
            Open organization workspace <ArrowRight size={16} aria-hidden="true" />
          </Link>
        </div>
      ) : <>
        {!token && <p className="mt-3 text-slate-600">Open the link from your invitation email or paste it below.</p>}
        {token && !current && <p className="mt-3" role="status">Checking invitation…</p>}
        {current?.error && <p className="workspace-error mt-3" role="alert">{current.error}</p>}
        {current?.error && <button className="workspace-secondary mt-3" onClick={() => setAttempt(attempt + 1)}>Check again</button>}
        {current?.details && <>
          <dl className="setup-pairs mt-5">
            <div><dt>Organization</dt><dd>{current.details.organization}</dd></div>
            <div><dt>Assigned role</dt><dd>{workspaceRoleLabel[getWorkspaceRole(current.details.role)]}</dd></div>
          </dl>
          {!isAuthenticated ? <>
            <p className="mt-4 text-slate-600">Use the email address that received the invitation.</p>
            <div className="mt-5 flex flex-wrap gap-3">
              <button type="button" className="primary-button" onClick={() => setSigningIn(true)}>Sign in to accept</button>
              <Link className="workspace-secondary" to="/register" state={{ returnTo: '/accept-invitation' }}>Create an account</Link>
            </div>
          </> : current.details.matchesAccount === true ? <>
            {acceptError && <p className="workspace-error mt-3" role="alert">{acceptError}</p>}
            <button type="button" className="primary-button mt-5" disabled={accepting} onClick={() => void accept()}>
              {accepting ? 'Accepting…' : 'Accept invitation'}<ArrowRight size={16} aria-hidden="true" />
            </button>
          </> : <>
            <p role="alert" className="workspace-error mt-3">This account does not match the invitation. Use the invited email address.</p>
            <button type="button" className="workspace-secondary mt-3" onClick={() => { signOut(); setSigningIn(true) }}>Use a different account</button>
          </>}
        </>}
        {(!token || current?.error) && <form className="setup-form mt-5" onSubmit={(event) => {
          event.preventDefault()
          const value = invitationToken(input)
          if (value) {
            rememberInvitation(value)
            setToken(value)
            setAttempt(attempt + 1)
            setInput('')
          } else {
            setToken('')
            setInput('')
          }
        }}>
          <label htmlFor="invitation-link">Invitation link or token</label>
          <input id="invitation-link" type="password" className="form-input" value={input} autoComplete="off"
            onChange={(event) => setInput(event.target.value)} maxLength={750} required />
          <button className="workspace-secondary" disabled={!input.trim()}>Review invitation</button>
        </form>}
      </>}
    </section>
    <LegalLinks className="mt-8" />
  </main>
}
