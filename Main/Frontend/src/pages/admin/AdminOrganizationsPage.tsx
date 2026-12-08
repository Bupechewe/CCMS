import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { getOrganizationsPage } from '../../api/admin'
import { Button, EmptyState, Skeleton } from '../../components/ui'
import { DashboardHeader } from '../../components/WorkspacePanels'
import { LoadFailure, Pager, StatusBadge } from '../../features/admin/AdminParts'
import { useDebounced } from '../../hooks/useDebounced'

export default function AdminOrganizationsPage() {
  const [text, setText] = useState('')
  const [page, setPage] = useState(1)
  const search = useDebounced(text.trim())
  const organizations = useQuery({
    queryKey: ['admin', 'organizations', search, page],
    queryFn: () => getOrganizationsPage(search, page),
    placeholderData: keepPreviousData,
  })

  return (
    <div className="workspace">
      <DashboardHeader title="Organizations" description="Suspend or restore an organization. Complaint content is not available here." />
      <section className="workspace-panel">
        <label htmlFor="organization-search" className="grid gap-1 text-sm font-semibold text-primary">
          Search by name or address
          <input id="organization-search" type="search" className="form-input" maxLength={100} value={text}
            onChange={(event) => { setText(event.target.value); setPage(1) }} />
        </label>
        {organizations.isPending ? <Skeleton label="Loading organizations…" rows={5} />
          : organizations.isError
            ? <LoadFailure error={organizations.error} what="organizations" onRetry={() => void organizations.refetch()} />
            : organizations.data.items.length === 0
              ? <EmptyState title="No organizations match this search"
                action={text ? <Button variant="secondary" onClick={() => setText('')}>Clear search</Button> : undefined} />
              : <>
                <ul className="workspace-rows">
                  {organizations.data.items.map((organization) => (
                    <li key={organization.id}>
                      <div className="min-w-0">
                        <Link className="workspace-record-link" to={`/admin/organizations/${organization.id}`}>{organization.name}</Link>
                        <p className="workspace-meta">{organization.slug} · {organization.memberCount} members</p>
                      </div>
                      <div className="workspace-row-state"><StatusBadge status={organization.status} /></div>
                    </li>
                  ))}
                </ul>
                <Pager result={organizations.data} onPage={setPage} />
              </>}
      </section>
    </div>
  )
}
