import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { acceptTerms, getPendingTerms } from '../../api/legal'
import { apiError, refusalMessage } from '../../api/api-error'
import { LegalText } from '../../components/LegalText'
import { Button, ErrorReference, Message, Skeleton, usePageTitle } from '../../components/ui'
import { useAuth } from '../../stores/auth/useAuth'
import { useConfirmedSignOut } from '../auth/useConfirmedSignOut'

/** Shown in place of the app after new terms are published: accept them, or sign out. */
export default function TermsGate() {
  usePageTitle('Updated terms')
  const { user, updateUser } = useAuth()
  const { state, signOutEverywhere } = useConfirmedSignOut()
  const queryClient = useQueryClient()
  const pending = useQuery({ queryKey: ['pending-terms', user?.id], queryFn: getPendingTerms, staleTime: 0, gcTime: 0 })
  const [agreed, setAgreed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()
  const dialog = useRef<HTMLDialogElement>(null)
  const nothingLeft = pending.data?.length === 0

  useEffect(() => {
    const element = dialog.current
    if (element && !element.open) element.showModal()
  }, [])

  // Accepted in another tab in the meantime.
  useEffect(() => {
    if (nothingLeft) updateUser({ termsAcceptanceRequired: false })
  }, [nothingLeft, updateUser])

  async function accept() {
    if (!pending.data) return
    setBusy(true)
    setFailure(undefined)
    try {
      await acceptTerms(pending.data.map((document) => document.versionKey))
      queryClient.removeQueries({ queryKey: ['pending-terms'] })
      updateUser({ termsAcceptanceRequired: false })
    } catch (error) {
      if (apiError(error)?.code === 'terms_changed') {
        setAgreed(false)
        await pending.refetch()
      }
      setFailure({ message: refusalMessage(error, 'Unable to record your agreement.'), error })
      setBusy(false)
    }
  }

  return (
    <main className="session-gate">
      <dialog ref={dialog} className="ui-dialog terms-dialog" aria-labelledby="terms-title"
        aria-describedby="terms-intro" onCancel={(event) => event.preventDefault()}
        // Browsers close a modal on a repeated Escape even when cancelling it was refused.
        onClose={(event) => event.currentTarget.showModal()}>
        <h1 id="terms-title">The terms have changed</h1>
        <p id="terms-intro">Read and accept them to carry on, or sign out.</p>

        {pending.isPending && <Skeleton label="Loading the terms…" rows={4} />}
        {pending.isError && <>
          <Message tone="error">Unable to load the terms.<ErrorReference error={pending.error} /></Message>
          <Button variant="secondary" onClick={() => void pending.refetch()}>Try again</Button>
        </>}
        {pending.data?.map((document) => (
          <section key={document.versionKey} className="terms-scroll" tabIndex={0}
            aria-label={`Terms of use${document.organizationName ? ` of ${document.organizationName}` : ''}`}>
            <h2>{document.organizationName ?? 'Platform'} terms, version {document.version}</h2>
            {document.isDraft && <p className="workspace-meta">Draft wording, not yet confirmed.</p>}
            <LegalText body={document.body} headingLevel={3} />
            <p className="legal-notice">{document.suspensionNotice}</p>
          </section>
        ))}

        {pending.data && pending.data.length > 0 && (
          <label className="terms-check">
            <input type="checkbox" checked={agreed} onChange={(event) => setAgreed(event.target.checked)} />
            <span>I have read and agree to these terms.</span>
          </label>
        )}
        {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
        {state === 'failed' && <Message tone="error">Unable to sign out. Try again.</Message>}

        <div className="ui-dialog-actions">
          <Button variant="secondary" busy={state === 'pending'} busyLabel="Signing out..."
            onClick={() => void signOutEverywhere()}>Sign out</Button>
          <Button busy={busy} busyLabel="Saving..." disabled={!agreed || !pending.data?.length}
            onClick={() => void accept()}>Accept and continue</Button>
        </div>
      </dialog>
    </main>
  )
}
