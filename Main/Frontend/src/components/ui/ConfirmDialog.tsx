import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Button } from './Button'
import { ConfirmContext } from './confirm-context'
import type { ConfirmOptions } from './confirm-context'

interface Pending extends ConfirmOptions { resolve: (answer: boolean) => void }

/** Centred confirmation dialog that replaces the browser's confirm pop-up. Wrap the app once. */
export function ConfirmProvider({ children }: { children: ReactNode }) {
  const [pending, setPending] = useState<Pending | null>(null)
  const dialog = useRef<HTMLDialogElement>(null)

  const confirm = useCallback((options: ConfirmOptions) => new Promise<boolean>((resolve) => setPending({ ...options, resolve })), [])

  useEffect(() => {
    const element = dialog.current
    if (pending && element && !element.open) element.showModal()
  }, [pending])

  function answer(value: boolean) {
    // Closing before it is removed lets the browser give the focus back to what opened it.
    dialog.current?.close()
    pending?.resolve(value)
    setPending(null)
  }

  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      {pending && (
        <dialog ref={dialog} className="ui-dialog" aria-labelledby="ui-confirm-title" aria-describedby="ui-confirm-text" onCancel={(event) => { event.preventDefault(); answer(false) }}>
          <h2 id="ui-confirm-title">{pending.title}</h2>
          <p id="ui-confirm-text">{pending.message}</p>
          <div className="ui-dialog-actions">
            <Button variant="secondary" onClick={() => answer(false)} autoFocus>Cancel</Button>
            <Button variant={pending.destructive ? 'danger-solid' : 'primary'} onClick={() => answer(true)}>{pending.confirmLabel ?? 'Confirm'}</Button>
          </div>
        </dialog>
      )}
    </ConfirmContext.Provider>
  )
}
