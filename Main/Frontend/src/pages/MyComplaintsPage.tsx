import { Skeleton } from '../components/ui'
import { useState } from 'react'
import { DashboardHeader, Pager, PersonalRows, WorkspaceError, WorkspacePanel } from '../components/WorkspacePanels'
import { useMyComplaints } from '../hooks/useWorkspace'

export default function MyComplaintsPage() {
  const [page, setPage] = useState(1)
  const query = useMyComplaints(page)

  return (
    <div className="workspace">
      <DashboardHeader title="My complaints" description="Track complaints submitted with your account across organizations." />
      <WorkspacePanel title="Submitted complaints">
        {query.isError ? <WorkspaceError message="Unable to load your complaints." onRetry={() => void query.refetch()} error={query.error} />
          : !query.data ? <Skeleton label="Loading your complaints…" rows={5} />
            : <>
              <PersonalRows items={query.data.items} />
              <Pager page={query.data.page} hasMore={query.data.hasMore} onChange={setPage} />
            </>}
      </WorkspacePanel>
    </div>
  )
}
