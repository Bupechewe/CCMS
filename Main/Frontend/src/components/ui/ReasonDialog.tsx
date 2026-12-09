import { useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { refusalMessage } from '../../api/api-error'
import { Button } from './Button'
import { ErrorReference } from './ErrorReference'
import { Message } from './Message'

/**
 * A confirmation that also records why. It stays open, showing what went wrong, until the action succeeds
 * or is cancelled.
 */
export function ReasonDialog({ title, message, confirmLabel, destructive = false, children, onSubmit, onClose }: {
  title: string
  message: string
  confirmLabel: string
  destructive?: boolean
  /** Anything the person should read before deciding. */
  children?: ReactNode
  onSubmit: (reason: string) => Promise<void>
  onClose: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()

  // Closed before it is removed, so that the browser gives the focus back to what opened it.
  useLayoutEffect(() => {
    const element = dialog.current
    if (element && !element.open) element.showModal()
    return () => element?.close()
  }, [])

  async function submit() {
    setBusy(true)
    setFailure(undefined)
    try {
      await onSubmit(reason.trim())
      onClose()
    } catch (error) {
      setFailure({ message: refusalMessage(error, 'That could not be done. Try again.'), error })
      setBusy(false)
    }
  }

  return (
    <dialog ref={dialog} className="ui-dialog" aria-labelledby="ui-reason-title"
      onCancel={(event) => { event.preventDefault(); if (!busy) onClose() }}>
      <h2 id="ui-reason-title">{title}</h2>
      <p>{message}</p>
      {children}
      <form className="mt-4 grid gap-2" onSubmit={(event) => { event.preventDefault(); void submit() }}>
        <label htmlFor="ui-reason" className="text-sm font-semibold text-primary">Reason (kept in the audit trail)</label>
        <textarea id="ui-reason" className="form-input" rows={3} maxLength={500} required autoFocus
          value={reason} onChange={(event) => setReason(event.target.value)} />
        {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
        <div className="ui-dialog-actions">
          <Button variant="secondary" onClick={onClose} disabled={busy}>Cancel</Button>
          <Button type="submit" variant={destructive ? 'danger-solid' : 'primary'} busy={busy} busyLabel="Working..."
            disabled={!reason.trim()}>{confirmLabel}</Button>
        </div>
      </form>
    </dialog>
  )
}
