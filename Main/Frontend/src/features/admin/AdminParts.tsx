import type { ReactNode } from 'react'
import type { AdminPage } from '../../api/admin'
import { Badge, Button, ErrorReference, Message, canRetry, failureMessage } from '../../components/ui'

const statusTone = { Active: 'success', Suspended: 'danger', Deactivated: 'warning', Unverified: 'info', 'Deletion pending': 'warning', Deleted: 'info' } as const

export function StatusBadge({ status }: { status: keyof typeof statusTone }) {
  return <Badge tone={statusTone[status]}>{status}</Badge>
}

export function LoadFailure({ error, what, onRetry }: { error: unknown; what: string; onRetry: () => void }) {
  return (
    <div className="grid justify-items-start gap-2">
      <Message tone="error">{failureMessage(error, `Unable to load ${what}.`)}<ErrorReference error={error} /></Message>
      {canRetry(error) && <Button variant="secondary" onClick={onRetry}>Try again</Button>}
    </div>
  )
}

export function Pager({ result, onPage }: { result: AdminPage<unknown>; onPage: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(result.total / Math.max(1, result.pageSize)))
  if (pages === 1) return null
  return (
    <div className="workspace-pager">
      <Button variant="secondary" disabled={result.page <= 1} onClick={() => onPage(result.page - 1)}>Previous</Button>
      <span>Page {result.page} of {pages}</span>
      <Button variant="secondary" disabled={result.page >= pages} onClick={() => onPage(result.page + 1)}>Next</Button>
    </div>
  )
}

export function Facts({ items }: { items: Array<[string, ReactNode]> }) {
  return (
    <dl className="grid gap-x-6 gap-y-3 text-sm [grid-template-columns:repeat(auto-fit,minmax(min(100%,13rem),1fr))]">
      {items.map(([label, value]) => (
        <div key={label} className="min-w-0">
          <dt className="text-muted">{label}</dt>
          <dd className="font-semibold text-primary [overflow-wrap:anywhere]">{value}</dd>
        </div>
      ))}
    </dl>
  )
}
