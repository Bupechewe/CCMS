import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router'
import { getAuditTrail, type AdminPerson } from '../../api/admin'
import { EmptyState, Skeleton } from '../../components/ui'
import { DashboardHeader } from '../../components/WorkspacePanels'
import { formatWorkspaceDate } from '../../components/workspaceDate'
import { timeZoneLabel } from '../../config/timeZone'
import { LoadFailure, Pager } from '../../features/admin/AdminParts'

function eventLabel(type: string) {
  const words = type.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

const person = (value: AdminPerson) => `${value.fullName}${value.email ? ` (${value.email})` : ''}`

export default function AdminAuditPage() {
  const [params, setParams] = useSearchParams()
  const number = (name: string) => Number(params.get(name)) || undefined
  const filter = { userId: number('userId'), organizationId: number('organizationId'), page: number('page') ?? 1 }
  const trail = useQuery({
    queryKey: ['admin', 'audit', filter],
    queryFn: () => getAuditTrail(filter),
    placeholderData: keepPreviousData,
  })
  const filtered = Boolean(filter.userId || filter.organizationId)

  function goTo(page: number) {
    setParams((current) => { current.set('page', String(page)); return current })
  }

  return (
    <div className="workspace">
      <DashboardHeader title="Audit trail" description={`Sign-ins and account and organization changes. Times are ${timeZoneLabel()}.`} />
      {filtered && <p><Link className="workspace-link" to="/admin/audit">Show everything</Link></p>}
      <section className="workspace-panel">
        {trail.isPending ? <Skeleton label="Loading the audit trail…" rows={6} />
          : trail.isError ? <LoadFailure error={trail.error} what="the audit trail" onRetry={() => void trail.refetch()} />
            : trail.data.items.length === 0 ? <EmptyState title={filtered ? 'Nothing recorded for this filter' : 'Nothing recorded yet'} />
              : <>
                <ul className="workspace-rows">
                  {trail.data.items.map((entry) => (
                    <li key={entry.id}>
                      <div className="min-w-0 [overflow-wrap:anywhere]">
                        <p className="workspace-record-link">{eventLabel(entry.eventType)}</p>
                        {entry.account && <p className="workspace-meta">Account: {person(entry.account)}</p>}
                        {entry.organizationName && <p className="workspace-meta">Organization: {entry.organizationName}</p>}
                        {entry.actor && entry.actor.id !== entry.account?.id && <p className="workspace-meta">By: {person(entry.actor)}</p>}
                        {entry.reason && <p className="workspace-meta">Reason: {entry.reason}</p>}
                        {entry.details && <p className="workspace-meta">{entry.details}</p>}
                      </div>
                      <div className="workspace-meta">
                        <p>{formatWorkspaceDate(entry.occurredAt, true)}</p>
                        {entry.ipAddress && <p>{entry.ipAddress}</p>}
                      </div>
                    </li>
                  ))}
                </ul>
                <Pager result={trail.data} onPage={goTo} />
              </>}
      </section>
    </div>
  )
}
