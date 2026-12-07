import type { HTMLAttributes } from 'react'

type Tone = 'info' | 'success' | 'warning' | 'error'

/** Errors are announced at once (role=alert); other tones are polite status messages. */
export function Message({ tone = 'info', className = '', ...rest }: HTMLAttributes<HTMLParagraphElement> & { tone?: Tone }) {
  return <p role={tone === 'error' ? 'alert' : 'status'} className={`ui-message ${tone === 'info' ? '' : `ui-message-${tone}`} ${className}`.trim()} {...rest} />
}
