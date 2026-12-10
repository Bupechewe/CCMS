import { useQuery } from '@tanstack/react-query'
import { ArrowRight, Building2, Users } from 'lucide-react'
import { Link } from 'react-router'
import { getAuditTrail, getOverview, getPlatformHealth, type AdminHealth } from '../../api/admin'
import { Badge, Card, EmptyState, Skeleton } from '../../components/ui'
import { DashboardHeader, WorkspacePanel } from '../../components/WorkspacePanels'
import { formatWorkspaceDate } from '../../components/workspaceDate'
import { timeZoneLabel } from '../../config/timeZone'
import { LoadFailure } from '../../features/admin/AdminParts'

function eventLabel(type: string) {
  const words = type.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

type Tone = 'success' | 'warning' | 'danger' | 'info'

/** Three plain answers taken from the health report. */
function summarize(health: AdminHealth): Array<{ name: string; tone: Tone; label: string }> {
  const database = health.checks.find((check) => check.name.toLowerCase().includes('database'))
  const databaseStatus = database?.status ?? (health.checks.every((check) => check.status === 'Healthy') ? 'Healthy' : 'Unhealthy')
  const { email, jobs } = health
  return [
    {
      name: 'Database',
      tone: databaseStatus === 'Healthy' ? 'success' : databaseStatus === 'Degraded' ? 'warning' : 'danger',
      label: databaseStatus === 'Healthy' ? 'Healthy' : databaseStatus === 'Degraded' ? 'Degraded' : 'Not working',
    },
    {
      name: 'Email delivery',
      ...(!email.deliveryEnabled ? { tone: 'warning', label: 'Off' }
        : email.failed > 0 ? { tone: 'danger', label: `${email.failed} gave up` }
          : email.pending > 0 ? { tone: 'info', label: `${email.pending} waiting` }
            : { tone: 'success', label: 'Working' }),
    } as { name: string; tone: Tone; label: string },
    {
      name: 'Background jobs',
      ...(jobs.some((job) => job.enabled && job.lastRunSucceeded === false) ? { tone: 'danger', label: 'A job failed' }
        : jobs.some((job) => !job.enabled) ? { tone: 'warning', label: 'Some are off' }
          : { tone: 'success', label: 'Running' }),
    } as { name: string; tone: Tone; label: string },
  ]
}

export default function AdminOverviewPage() {
  const overview = useQuery({ queryKey: ['admin', 'overview'], queryFn: getOverview })
  const health = useQuery({ queryKey: ['admin', 'health'], queryFn: getPlatformHealth })
  const recent = useQuery({
    queryKey: ['admin', 'audit', 'recent'],
    queryFn: () => getAuditTrail({ page: 1, pageSize: 10 }),
  })

  const figures = overview.data && [
    ['Total accounts', overview.data.totalAccounts],
    ['Active accounts', overview.data.activeAccounts],
    ['Suspended accounts', overview.data.suspendedAccounts],
    ['Total organizations', overview.data.totalOrganizations],
    ['Suspended organizations', overview.data.suspendedOrganizations],
    ['Platform administrators', overview.data.platformAdministrators],
  ] as const

  return (
    <div className="workspace">
      <DashboardHeader title="Overview" description="Accounts, organizations and system health at a glance. Complaint content is never shown here." />

      {overview.isPending ? <Skeleton label="Loading the figures…" variant="cards" rows={6} />
        : overview.isError ? <LoadFailure error={overview.error} what="the figures" onRetry={() => void overview.refetch()} />
          : <section aria-label="Figures" className="grid gap-3 [grid-template-columns:repeat(auto-fit,minmax(min(100%,16rem),1fr))]">
            {figures!.map(([label, value]) => (
              <Card key={label} className="grid gap-1">
                <p className="text-sm text-muted">{label}</p>
                <p className="text-3xl font-bold text-primary">{value}</p>
              </Card>
            ))}
          </section>}

      <WorkspacePanel title="System health" action={{ label: 'Open health', to: '/admin/health' }}>
        {health.isPending ? <Skeleton label="Checking system health…" rows={3} />
          : health.isError ? <LoadFailure error={health.error} what="system health" onRetry={() => void health.refetch()} />
            : <ul className="workspace-rows">
              {summarize(health.data).map((item) => (
                <li key={item.name}><span>{item.name}</span><Badge tone={item.tone}>{item.label}</Badge></li>
              ))}
            </ul>}
      </WorkspacePanel>

      <WorkspacePanel title="Recent admin actions" action={{ label: 'Open audit trail', to: '/admin/audit' }}>
        {recent.isPending ? <Skeleton label="Loading recent actions…" rows={4} />
          : recent.isError ? <LoadFailure error={recent.error} what="recent actions" onRetry={() => void recent.refetch()} />
            : recent.data.items.length === 0 ? <EmptyState title="Nothing recorded yet">Account and organization changes will appear here.</EmptyState>
              : <>
                <p className="workspace-meta">Times are {timeZoneLabel()}.</p>
                <ul className="workspace-rows">
                  {recent.data.items.map((entry) => (
                    <li key={entry.id}>
                      <div className="min-w-0 [overflow-wrap:anywhere]">
                        <p className="workspace-record-link">{eventLabel(entry.eventType)}</p>
                        <p className="workspace-meta">By: {entry.actor?.fullName ?? entry.account?.fullName ?? 'System'}</p>
                        {entry.reason && <p className="workspace-meta">Reason: {entry.reason}</p>}
                      </div>
                      <p className="workspace-meta">{formatWorkspaceDate(entry.occurredAt, true)}</p>
                    </li>
                  ))}
                </ul>
              </>}
      </WorkspacePanel>

      <WorkspacePanel title="Quick links">
        <div className="flex flex-wrap gap-3">
          <Link className="ui-button ui-button-secondary" to="/admin/accounts"><Users size={17} aria-hidden="true" /> Accounts <ArrowRight size={16} aria-hidden="true" /></Link>
          <Link className="ui-button ui-button-secondary" to="/admin/organizations"><Building2 size={17} aria-hidden="true" /> Organizations <ArrowRight size={16} aria-hidden="true" /></Link>
        </div>
      </WorkspacePanel>
    </div>
  )
}
