import type { HTMLAttributes } from 'react'

export function Card({ lift = false, className = '', ...rest }: HTMLAttributes<HTMLDivElement> & { lift?: boolean }) {
  return <div className={`ui-card ${lift ? 'ui-card-lift' : ''} ${className}`.trim()} {...rest} />
}
