import { createContext, useContext } from 'react'

export interface Toaster {
  success: (message: string) => void
  /** reference is shown under the message so it can be quoted when asking for help. */
  error: (message: string, reference?: string) => void
}

/** Without a provider (a bare component test) toasts are dropped. */
export const ToastContext = createContext<Toaster>({ success: () => undefined, error: () => undefined })

export function useToast(): Toaster {
  return useContext(ToastContext)
}
