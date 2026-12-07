import { Skeleton } from '../components/ui'
import { useState } from 'react'
import { RefreshCw, Search } from 'lucide-react'
import { timeZoneLabel } from '../config/timeZone'
import { useSearchParams } from 'react-router'
import { priorityLabel } from '../api/organization-profile'
import type { QueueFilters } from '../api/workspace'
import { DashboardHeader, Pager, QueueRows, WorkspaceError, WorkspacePanel } from '../components/WorkspacePanels'
import { usePriorityOptions } from '../hooks/usePriorityOptions'
import { useReportFilters, useWorkQueue } from '../hooks/useWorkspace'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { canAdminister, getWorkspaceRole } from '../stores/organizations/workspaceRoles'

const buckets = [
  ['all', 'All complaints'], ['open', 'Open'], ['unassigned', 'Unassigned'], ['overdue', 'Overdue'],
  ['urgent', 'Urgent'], ['awaiting-response', 'Awaiting reply'], ['in-progress', 'In progress'],
  ['completed', 'Resolved or closed'], ['resolved', 'Resolved'], ['closed', 'Closed'], ['new-assignments', 'New assignments (last 7 days)'],
]
const sorts = [['newest', 'Newest first'], ['oldest', 'Oldest first'], ['due', 'Next deadline'], ['priority', 'Highest priority']]
const priorities = ['Low', 'Normal', 'High', 'Urgent']

export default function ComplaintsPage({ historyOnly = false }: { historyOnly?: boolean }) {
  const [filtersOpen, setFiltersOpen] = useState(false)
  const { activeOrganization } = useActiveOrganization()
  const role = getWorkspaceRole(activeOrganization?.role)
  const handler = role === 'handler'
  const { data: reportFilters } = useReportFilters(canAdminister(role) ? activeOrganization?.id : undefined)
  const [params, setParams] = useSearchParams()
  const requestedPage = Number(params.get('page'))
  const filters: QueueFilters = {
    search: params.get('search') ?? '',
    status: params.get('status') ?? '',
    priority: params.get('priority') ?? '',
    from: params.get('from') ?? '',
    to: params.get('to') ?? '',
    departmentId: params.get('departmentId') || undefined,
    categoryId: params.get('categoryId') || undefined,
    handlerId: params.get('handlerId') || undefined,
    focus: historyOnly ? 'completed' : params.get('focus') ?? 'all',
    sort: params.get('sort') ?? 'newest',
    page: Number.isInteger(requestedPage) && requestedPage >= 1 ? requestedPage : 1,
  }
  const priorityOptions = usePriorityOptions(activeOrganization?.id)
  const priorityLevels = priorityOptions.data?.map((option) => option.priority) ?? priorities
  const classification = ([
    ['departmentId', 'Department', reportFilters?.departments, 'No department'],
    ['categoryId', 'Category', reportFilters?.categories, 'No category'],
    ['handlerId', 'Handler', reportFilters?.handlers, 'Unassigned'],
  ] as const).flatMap(([key, label, choices, unassigned]) => {
    const id = filters[key]
    if (!id) return []
    return [{ key, label, id, name: id === '0' ? unassigned : choices?.find((item) => String(item.id) === id)?.name ?? `#${id}` }]
  })
  const query = useWorkQueue(filters)
  const result = query.data
  const statuses = [...new Set([...(result?.statuses ?? []), ...(filters.status ? [filters.status] : [])])]

  function setPage(page: number) {
    const next = new URLSearchParams(params)
    if (page > 1) next.set('page', String(page))
    else next.delete('page')
    setParams(next)
  }

  return (
    <div className="workspace">
      <DashboardHeader title={historyOnly ? 'Work history' : handler ? 'Assigned complaints' : 'Complaint queue'} context={activeOrganization?.name}
        description={historyOnly ? 'Review resolved and closed complaints currently assigned to you.' : handler ? 'Find a case assigned to you and keep track of upcoming deadlines.' : 'Find complaints, review deadlines, and see who is handling each case.'}>
        <button type="button" className="workspace-header-secondary" onClick={() => void query.refetch()} disabled={!activeOrganization || query.isFetching}>
          <RefreshCw size={17} aria-hidden="true" />{query.isFetching ? 'Refreshing…' : 'Refresh'}
        </button>
      </DashboardHeader>
      <WorkspacePanel title="Complaint records">
        {classification.length > 0 && <div className="workspace-quick-links" role="group" aria-label="Filters from analytics">
          {classification.map(({ key, label, name }) => (
            <button key={key} type="button" className="workspace-secondary" onClick={() => {
              const next = new URLSearchParams(params)
              next.delete(key)
              next.delete('page')
              setParams(next)
            }}>{label}: {name} <span aria-hidden="true">×</span><span className="sr-only"> Remove filter</span></button>
          ))}
        </div>}
        {activeOrganization && <button type="button" className="ui-button ui-button-secondary filter-toggle" aria-expanded={filtersOpen} aria-controls="queue-filters" onClick={() => setFiltersOpen((open) => !open)}>{filtersOpen ? 'Hide filters' : 'Filters'}</button>}
        {activeOrganization && <div id="queue-filters" className="filter-collapse" data-open={filtersOpen}><div><form className="workspace-filters workspace-queue-filters" key={JSON.stringify({ ...filters, page: 1 })} onSubmit={(event) => {
          event.preventDefault()
          const next = new URLSearchParams()
          new FormData(event.currentTarget).forEach((value, name) => {
            if (typeof value === 'string' && value.trim()) next.set(name, value.trim())
          })
          setParams(next)
        }}>
          {classification.map(({ key, id }) => <input type="hidden" key={key} name={key} value={id} />)}
          <label>Search<input name="search" type="search" className="form-input" maxLength={200} placeholder="Subject or reference" defaultValue={filters.search} /></label>
          {!historyOnly && <div className="workspace-field"><label htmlFor="queue-focus">Queue</label><select id="queue-focus" name="focus" className="form-input" defaultValue={filters.focus}>{buckets.filter(([value]) => !handler || value !== 'unassigned').map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></div>}
          <div className="workspace-field"><label htmlFor="queue-status">Status</label><select id="queue-status" name="status" className="form-input" defaultValue={filters.status}><option value="">Any status</option>{statuses.map((status) => <option key={status}>{status}</option>)}</select></div>
          <div className="workspace-field"><label htmlFor="queue-priority">Priority</label><select id="queue-priority" name="priority" className="form-input" defaultValue={filters.priority}><option value="">Any priority</option>{priorityLevels.map((priority) => <option key={priority} value={priority}>{priorityLabel(priorityOptions.data, priority)}</option>)}</select></div>
          <div className="workspace-field"><label htmlFor="queue-sort">Sort by</label><select id="queue-sort" name="sort" className="form-input" defaultValue={filters.sort}>{sorts.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></div>
          <label>Submitted from ({timeZoneLabel()})<input name="from" type="date" className="form-input" defaultValue={filters.from} /></label>
          <label>Submitted to ({timeZoneLabel()})<input name="to" type="date" className="form-input" defaultValue={filters.to} /></label>
          <div className="flex flex-wrap gap-2">
            <button type="submit" className="workspace-secondary"><Search size={16} aria-hidden="true" />Apply filters</button>
            {params.size > 0 && <button type="button" className="workspace-secondary" onClick={() => setParams({})}>Clear</button>}
          </div>
        </form></div></div>}
        {!activeOrganization ? <p className="workspace-empty">Select an organization to view its complaint queue.</p>
          : query.isError ? <WorkspaceError message="Unable to load this complaint queue. Check your filters and access." onRetry={() => void query.refetch()} error={query.error} />
            : !result ? <Skeleton label="Loading complaints…" variant="table" rows={6} />
              : <>
                <QueueRows items={result.items} mode={handler ? 'handler' : 'staff'} asOf={result.asOf} priorities={priorityOptions.data} emptyAction={params.size > 0 ? <button type="button" className="workspace-secondary" onClick={() => setParams({})}>Clear filters</button> : undefined} />
                <Pager page={result.page} hasMore={result.hasMore} onChange={setPage} />
              </>}
      </WorkspacePanel>
    </div>
  )
}
