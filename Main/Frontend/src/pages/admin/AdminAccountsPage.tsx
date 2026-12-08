import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { getAccounts } from '../../api/admin'
import { Badge, Button, EmptyState, Skeleton } from '../../components/ui'
import { DashboardHeader } from '../../components/WorkspacePanels'
import { LoadFailure, Pager, StatusBadge } from '../../features/admin/AdminParts'
import { useDebounced } from '../../hooks/useDebounced'

export default function AdminAccountsPage() {
  const [text, setText] = useState('')
  const [page, setPage] = useState(1)
  const search = useDebounced(text.trim())
  const accounts = useQuery({
    queryKey: ['admin', 'accounts', search, page],
    queryFn: () => getAccounts(search, page),
    placeholderData: keepPreviousData,
  })

  return (
    <div className="workspace">
      <DashboardHeader title="Accounts" description="Find an account to unlock it, send a password code, or suspend and restore it." />
      <section className="workspace-panel">
        <label htmlFor="account-search" className="grid gap-1 text-sm font-semibold text-primary">
          Search by name or email
          <input id="account-search" type="search" className="form-input" maxLength={100} value={text}
            onChange={(event) => { setText(event.target.value); setPage(1) }} />
        </label>
        {accounts.isPending ? <Skeleton label="Loading accounts…" rows={5} />
          : accounts.isError ? <LoadFailure error={accounts.error} what="accounts" onRetry={() => void accounts.refetch()} />
            : accounts.data.items.length === 0
              ? <EmptyState title="No accounts match this search"
                action={<Button variant="secondary" onClick={() => setText('')}>Clear search</Button>} />
              : <>
                <ul className="workspace-rows">
                  {accounts.data.items.map((account) => (
                    <li key={account.id}>
                      <div className="min-w-0">
                        <Link className="workspace-record-link" to={`/admin/accounts/${account.id}`}>{account.fullName}</Link>
                        <p className="workspace-meta">{account.email}</p>
                      </div>
                      <div className="workspace-row-state">
                        {account.isPlatformAdmin && <Badge>Platform admin</Badge>}
                        {account.lockedUntil && <Badge tone="warning">Locked</Badge>}
                        <StatusBadge status={account.status} />
                      </div>
                    </li>
                  ))}
                </ul>
                <Pager result={accounts.data} onPage={setPage} />
              </>}
      </section>
    </div>
  )
}
