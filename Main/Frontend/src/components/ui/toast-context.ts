import { createContext, useContext } from 'react'

export interface Toaster {
  success: (message: string) => void
  error: (message: string) => void
}

/** Without a provider (a bare component test) toasts are dropped. */
export const ToastContext = createContext<Toaster>({ success: () => undefined, error: () => undefined })

export function useToast(): Toaster {
  return useContext(ToastContext)
}
