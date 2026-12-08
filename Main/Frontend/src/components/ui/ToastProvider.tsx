import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { isAxiosError } from 'axios'
import { ToastContext, type Toaster } from './toast-context'
import { ErrorReference } from './ErrorReference'
import { reportClientError } from '../../api/error-report'

interface Toast { id: number; tone: 'success' | 'error'; message: string; reference?: string }

/** Short confirmations that fade out by themselves. Errors stay longer and are announced at once. */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([])
  const next = useRef(1)
  const timers = useRef(new Map<number, number>())

  const dismiss = useCallback((id: number) => {
    window.clearTimeout(timers.current.get(id))
    timers.current.delete(id)
    setToasts((current) => current.filter((toast) => toast.id !== id))
  }, [])

  const push = useCallback((tone: Toast['tone'], message: string, reference?: string) => {
    const id = next.current++
    setToasts((current) => [...current.slice(-2), { id, tone, message, reference }])
    timers.current.set(id, window.setTimeout(() => dismiss(id), tone === 'error' ? 8000 : 4500))
  }, [dismiss])

  const toaster = useMemo<Toaster>(() => ({ success: (message) => push('success', message), error: (message, reference) => push('error', message, reference) }), [push])

  useEffect(() => {
    const pending = timers.current
    // Anything that escapes every handler still gets a calm message instead of a silent failure.
    const onRejection = (event: PromiseRejectionEvent) => {
      if (isAxiosError(event.reason) || (event.reason instanceof DOMException && event.reason.name === 'AbortError')) return
      event.preventDefault()
      push('error', 'Something went wrong. Try again, and refresh the page if it keeps happening.', reportClientError(event.reason))
    }
    const onError = (event: ErrorEvent) => {
      if (event.message?.startsWith('ResizeObserver')) return
      push('error', 'Something went wrong. Try again, and refresh the page if it keeps happening.',
        reportClientError(event.error ?? event.message))
    }
    window.addEventListener('unhandledrejection', onRejection)
    window.addEventListener('error', onError)
    return () => {
      window.removeEventListener('unhandledrejection', onRejection)
      window.removeEventListener('error', onError)
      pending.forEach((timer) => window.clearTimeout(timer))
    }
  }, [push])

  return (
    <ToastContext.Provider value={toaster}>
      {children}
      <div className="ui-toasts" aria-live="polite" aria-atomic="false">
        {toasts.map((toast) => (
          <div key={toast.id} role={toast.tone === 'error' ? 'alert' : 'status'} className={`ui-toast ui-toast-${toast.tone}`}>
            <span>{toast.message}<ErrorReference value={toast.reference} /></span>
            <button type="button" className="ui-toast-close" aria-label="Dismiss message" onClick={() => dismiss(toast.id)}>×</button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  )
}
