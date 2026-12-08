import { useEffect, useState } from 'react'
import axios from 'axios'
import { ArrowLeft, KeyRound, Send } from 'lucide-react'
import { Link, useLocation, useParams, useSearchParams } from 'react-router'
import { useAuth } from '../stores/auth/useAuth'
import { getPublicTimeline, revokeComplaintCredential, sendPublicMessage, type PublicComplaintTimeline } from '../api/public-complaints'
import { clearSubmission, readSubmission } from '../api/submission-receipt'
import ComplaintAttachments from '../components/ComplaintAttachments'
import { LegalLinks } from '../components/LegalLinks'
import { DashboardHeader, WorkspacePanel } from '../components/WorkspacePanels'
import { formatWorkspaceDate } from '../components/workspaceDate'
import { Message, useConfirm } from '../components/ui'
import { ErrorReference } from '../components/ui/ErrorReference'

export default function PublicComplaintTrackingPage() {
  const { reference = '' } = useParams()
  const [searchParams] = useSearchParams()
  const registered = searchParams.get('mode') === 'registered'
  const anonymous = searchParams.get('mode') === 'anonymous'
  const { user } = useAuth()

  return <ComplaintTracking key={JSON.stringify([reference, registered, anonymous, user?.id])}
    reference={reference} registered={registered} anonymous={anonymous} signedIn={user !== null} />
}

const statusNotes = {
  Submitted: 'The organization has received your complaint.',
  'In progress': 'The organization is working on your complaint.',
  Resolved: 'The organization has recorded a resolution. Check the public replies for details.',
  Closed: 'The organization has closed your complaint. You can still review its updates.',
}

function ComplaintTracking({ reference, registered, anonymous, signedIn }: {
  reference: string
  registered: boolean
  anonymous: boolean
  signedIn: boolean
}) {
  const confirm = useConfirm()
  const location = useLocation()
  const initialToken = registered ? '' : readSubmission(reference)?.result.guestAccessToken ?? ''
  const [token, setToken] = useState(initialToken)
  const [submittedToken, setSubmittedToken] = useState(initialToken)
  const [timeline, setTimeline] = useState<PublicComplaintTimeline>()
  const [loading, setLoading] = useState(registered ? signedIn : Boolean(initialToken))
  const [revoking, setRevoking] = useState(false)
  const [refreshCount, setRefreshCount] = useState(0)
  const [error, setError] = useState<string>()
  const [timelineError, setTimelineError] = useState<string>()
  const [messageError, setMessageError] = useState<string>()
  const [messageFailure, setMessageFailure] = useState<unknown>()
  const [messageBody, setMessageBody] = useState('')
  const [sending, setSending] = useState(false)
  const [loadingOlder, setLoadingOlder] = useState(false)
  const guestToken = registered ? undefined : submittedToken

  useEffect(() => { clearSubmission(reference) }, [reference])

  useEffect(() => {
    if (registered ? !signedIn : !guestToken) return
    const controller = new AbortController()
    void getPublicTimeline(reference, guestToken, undefined, controller.signal)
      .then((result) => { if (!controller.signal.aborted) setTimeline(result) })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setTimeline(undefined)
        setError(axios.isAxiosError(caught) && caught.response?.status === 404
          ? registered
            ? 'This complaint is unavailable for the signed-in account.'
            : 'The reference or tracking credential is invalid, expired, or revoked.'
          : 'Tracking information is temporarily unavailable. Try again.')
      })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })

    return () => controller.abort()
  }, [reference, registered, signedIn, guestToken, refreshCount])

  async function sendResponse() {
    if (!timeline || !messageBody.trim() || sending) return
    setSending(true)
    setMessageError(undefined)
    setMessageFailure(undefined)
    try {
      const sent = await sendPublicMessage(reference, messageBody.trim(), guestToken)
      setTimeline((current) => current && {
        ...current,
        items: [{ kind: sent.messageType, body: sent.body, occurredAt: sent.createdAt, status: null }, ...current.items],
      })
      setMessageBody('')
    } catch (caught) {
      setMessageFailure(caught)
      setMessageError(axios.isAxiosError(caught) && caught.response?.status === 404
        ? 'This complaint is no longer accessible.' : 'Your response could not be sent. Try again.')
    } finally {
      setSending(false)
    }
  }

  async function loadOlder() {
    const before = timeline?.nextCursor
    if (!before || loadingOlder) return
    setLoadingOlder(true)
    setTimelineError(undefined)
    try {
      const page = await getPublicTimeline(reference, guestToken, before)
      setTimeline((current) => current?.nextCursor === before ? {
        ...current, items: [...current.items, ...page.items], nextCursor: page.nextCursor,
      } : current)
    } catch {
      setTimelineError('Unable to load older updates. Try again.')
    } finally {
      setLoadingOlder(false)
    }
  }

  async function revokeAccess() {
    if (!guestToken) return
    if (!await confirm({ title: 'Revoke tracking access?', message: 'This tracking credential is revoked permanently. You will not be able to follow this complaint with it again.', confirmLabel: 'Revoke access', destructive: true })) return
    setRevoking(true)
    try {
      await revokeComplaintCredential(reference, guestToken)
      clearSubmission(reference)
      setTimeline(undefined)
      setToken('')
      setSubmittedToken('')
      setError('The tracking credential has been revoked.')
    } catch {
      setError('Unable to revoke this tracking credential. Try again.')
    } finally {
      setRevoking(false)
    }
  }

  function refresh(nextToken = submittedToken) {
    if (loading || sending || loadingOlder || (!registered && !nextToken)) return
    setError(undefined)
    setTimelineError(undefined)
    setMessageError(undefined)
    setMessageFailure(undefined)
    setLoading(true)
    if (nextToken !== submittedToken) {
      setTimeline(undefined)
      setMessageBody('')
    }
    setSubmittedToken(nextToken)
    setRefreshCount((count) => count + 1)
  }

  return (
    <main className="min-h-screen bg-slate-50 px-4 py-8 sm:px-6">
      <div className="workspace max-w-4xl!">
        <Link to={registered ? '/my-complaints' : '/track'} className="workspace-link">
          <ArrowLeft size={16} aria-hidden="true" />{registered ? 'My complaints' : 'Track another complaint'}
        </Link>
        <DashboardHeader title="Complaint tracking" context={reference}
          description={registered ? 'Follow the updates on a complaint you submitted.' : 'Use the credential issued when you submitted the complaint.'}>
          {registered && signedIn && <button type="button" disabled={loading || sending || loadingOlder}
            onClick={() => refresh()} className="workspace-primary">Refresh complaint</button>}
        </DashboardHeader>

        {!registered && <WorkspacePanel title={anonymous ? "Anonymous access" : "Credential access"}>
          <form className="workspace-filters" onSubmit={(event) => { event.preventDefault(); refresh(token.trim()) }}>
            <div className="workspace-field grow">
              <label htmlFor="guest-token"><KeyRound className="mr-1 inline" size={16} aria-hidden="true" />Tracking credential</label>
              <input id="guest-token" type="password" value={token} onChange={(event) => setToken(event.target.value)} autoComplete="off" className="form-input" maxLength={128} />
            </div>
            <button type="submit" disabled={!token.trim() || loading || sending || loadingOlder || revoking} className="primary-button">View complaint</button>
          </form>
          <p className="workspace-meta">The public reference is not a substitute for this credential.</p>
        </WorkspacePanel>}

        {registered && !signedIn && <p className="workspace-meta">
          <Link to="/login" state={{ returnTo: location.pathname + location.search }} className="workspace-link">Sign in</Link> with the account that submitted the complaint.
        </p>}
        {loading && <p role="status" className="workspace-empty">Retrieving the latest complaint information…</p>}
        {error && <p role="alert" className="workspace-error">{error}</p>}

        {timeline && <>
          {timeline.readOnly && <Message tone="warning">
            This organization is currently suspended. You can read your complaint and its updates, but nothing new can be
            sent or uploaded.
          </Message>}
          <WorkspacePanel title="Complaint status">
            <p className="text-lg font-semibold break-words">{timeline.subject}</p>
            <div><span className="workspace-status">{timeline.status}</span></div>
            <p className="workspace-meta">{statusNotes[timeline.status]}</p>
            <p className="workspace-meta">Submitted {formatWorkspaceDate(timeline.submittedAt, true)}</p>
          </WorkspacePanel>

          <WorkspacePanel title="Latest updates">
            <ol className="case-timeline">
              {timeline.items.map((item, index) => (
                <li key={`${item.kind}:${item.occurredAt}:${index}`}>
                  <h3>{item.kind === 'Submitted' ? 'Complaint received'
                    : item.kind === 'PublicReply' ? 'Reply from the organization'
                      : item.kind === 'ComplainantResponse' ? 'Your response'
                        : item.kind === 'Reopened' ? 'Complaint reopened'
                          : `Status changed to ${item.status}`}</h3>
                  <p className="workspace-meta">{formatWorkspaceDate(item.occurredAt, true)}</p>
                  {item.body && <p className="mt-2 whitespace-pre-wrap break-words text-sm">{item.body}</p>}
                </li>
              ))}
            </ol>
            {timelineError && <p role="alert" className="workspace-error">{timelineError}</p>}
            {timeline.nextCursor && <button type="button" className="workspace-secondary" disabled={loadingOlder}
              onClick={() => void loadOlder()}>{loadingOlder ? 'Loading older updates…' : 'Load older updates'}</button>}
          </WorkspacePanel>

          {!timeline.readOnly && <WorkspacePanel title="Send a response">
            <form className="setup-form" onSubmit={(event) => { event.preventDefault(); void sendResponse() }}>
              <label htmlFor="public-response">Additional information</label>
              <textarea id="public-response" value={messageBody} onChange={(event) => setMessageBody(event.target.value)}
                maxLength={5000} className="form-input min-h-28" />
              {messageError && <p role="alert" className="workspace-error">{messageError}<ErrorReference error={messageFailure} /></p>}
              <button type="submit" disabled={!messageBody.trim() || sending} className="primary-button">
                {sending ? 'Sending…' : 'Send response'}<Send size={16} aria-hidden="true" />
              </button>
            </form>
          </WorkspacePanel>}

          <ComplaintAttachments scope={{ kind: 'public', reference, guestToken }} anonymous={anonymous} readOnly={timeline.readOnly} />
          {!registered && !timeline.readOnly && <button type="button" className="workspace-secondary"
            disabled={revoking || loading || sending || loadingOlder} onClick={() => void revokeAccess()}>
            {revoking ? 'Revoking…' : 'Revoke tracking credential'}
          </button>}
        </>}
      </div>
      <LegalLinks className="mt-8" />
    </main>
  )
}
