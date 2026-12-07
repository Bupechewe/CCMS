/** A calm placeholder while data loads. The label is read aloud; the bars are decoration. */
export function Skeleton({ label, rows = 4, variant = 'list' }: { label: string; rows?: number; variant?: 'list' | 'table' | 'cards' | 'text' }) {
  return (
    <div role="status" aria-busy="true" className={`ui-skeleton ui-skeleton-${variant}`}>
      <span className="ui-sr-only">{label}</span>
      {Array.from({ length: variant === 'cards' ? Math.min(rows, 4) : rows }, (_, index) => (
        <span key={index} className="ui-skeleton-bar" aria-hidden="true" style={{ width: variant === 'text' ? `${95 - index * 12}%` : undefined }} />
      ))}
    </div>
  )
}
