import { useQuery } from '@tanstack/react-query'
import { getPlatformHealth } from '../../api/admin'
import { Badge, Button, Skeleton } from '../../components/ui'
import { DashboardHeader, WorkspacePanel } from '../../components/WorkspacePanels'
import { formatWorkspaceDate } from '../../components/workspaceDate'
import { Facts, LoadFailure } from '../../features/admin/AdminParts'

const spaced = (name: string) => name.replace(/([a-z])([A-Z])/g, '$1 $2')

export default function AdminHealthPage() {
  const health = useQuery({ queryKey: ['admin', 'health'], queryFn: getPlatformHealth })

  return (
    <div className="workspace">
      <DashboardHeader title="System health" description="Whether the services, email delivery and scheduled jobs are working." />
      {health.isPending ? <Skeleton label="Checking system health…" rows={5} />
        : health.isError ? <LoadFailure error={health.error} what="system health" onRetry={() => void health.refetch()} />
          : <>
            <div>
              <Button variant="secondary" busy={health.isFetching} busyLabel="Checking..." onClick={() => void health.refetch()}>
                Check again
              </Button>
            </div>
            <WorkspacePanel title="Services">
              <ul className="workspace-rows">
                {health.data.checks.map((check) => (
                  <li key={check.name}>
                    <span>{spaced(check.name)}</span>
                    <Badge tone={check.status === 'Healthy' ? 'success' : check.status === 'Degraded' ? 'warning' : 'danger'}>
                      {check.status}
                    </Badge>
                  </li>
                ))}
              </ul>
            </WorkspacePanel>
            <WorkspacePanel title="Email">
              <Facts items={[
                ['Delivery', health.data.email.deliveryEnabled ? 'On' : 'Off'],
                ['Waiting to be sent', health.data.email.pending],
                ['Gave up sending', health.data.email.failed],
                ['Oldest waiting', formatWorkspaceDate(health.data.email.oldestPendingAt, true)],
              ]} />
            </WorkspacePanel>
            <WorkspacePanel title="Scheduled jobs">
              <p className="workspace-meta">Last run times are since the server started.</p>
              <ul className="workspace-rows">
                {health.data.jobs.map((job) => (
                  <li key={job.name}>
                    <div>
                      <p>{spaced(job.name)}</p>
                      <p className="workspace-meta">
                        {job.lastRunAt ? `Last run ${formatWorkspaceDate(job.lastRunAt, true)}` : 'Not run yet'}
                      </p>
                    </div>
                    <Badge tone={!job.enabled ? 'warning' : job.lastRunSucceeded === false ? 'danger' : 'success'}>
                      {!job.enabled ? 'Off' : job.lastRunSucceeded === false ? 'Last run failed' : 'On'}
                    </Badge>
                  </li>
                ))}
              </ul>
            </WorkspacePanel>
          </>}
    </div>
  )
}
