import type { HTMLAttributes } from 'react'

export function Badge({ tone = 'info', className = '', ...rest }: HTMLAttributes<HTMLSpanElement> & { tone?: 'info' | 'success' | 'warning' | 'danger' }) {
  return <span className={`ui-badge ${tone === 'info' ? '' : `ui-badge-${tone}`} ${className}`.trim()} {...rest} />
}
