import { Skeleton } from './ui'
import axios from 'axios'
import { timeZoneLabel, zoneDate } from '../config/timeZone'
import { Download, RefreshCw } from 'lucide-react'
import { useSearchParams } from 'react-router'
import { priorityLabel, type PriorityOption } from '../api/organization-profile'
import { readReportFilters, type ReportFilterOptions, type ReportFilters } from '../api/organization-reports'
import { usePriorityOptions } from '../hooks/usePriorityOptions'
import { useReportFilters, useWorkspaceReport } from '../hooks/useWorkspace'
import { exportComplaintReport } from './complaintReportExport'
import { Distribution, SubmissionTrend } from './WorkspaceCharts'
import { MetricCards, WorkspaceError, WorkspacePanel } from './WorkspacePanels'
import { formatWorkspaceDate } from './workspaceDate'

const dimensions = [
  ['departmentId', 'Department', 'departments', 'No department'],
  ['categoryId', 'Category', 'categories', 'No category'],
  ['handlerId', 'Handler', 'handlers', 'Unassigned'],
] as const


function reportError(error: unknown) {
  if (axios.isAxiosError<{ message?: string }>(error)) {
    if (error.response?.status === 403) return 'Your organization role does not permit report access.'
    if (error.response?.status === 400) return error.response.data?.message ?? 'Check your date range and filters.'
  }
  return 'Unable to load reporting data.'
}

function valueWithUnit(value: number | null | undefined, unit: string, empty: string) {
  return value == null ? empty : `${value.toFixed(1)}${unit}`
}

export function OrganizationAnalytics({ organizationId, organizationName, mode }: {
  organizationId: number
  organizationName: string
  mode: 'owner' | 'administrator' | 'analytics' | 'reports'
}) {
  const dashboard = mode === 'owner' || mode === 'administrator'
  const [params, setParams] = useSearchParams()
  const filters = readReportFilters(params)
  const report = useWorkspaceReport(organizationId, filters)
  const options = useReportFilters(organizationId)
  const { data: priorities } = usePriorityOptions(organizationId)
  const data = report.isError ? undefined : report.data

  const dateRange = { from: data?.from ?? filters.from ?? zoneDate(29), to: data?.to ?? filters.to ?? zoneDate() }
  const cohort = { ...filters, ...dateRange }
  const selectedDimensions = filterChoices(options.data, priorities)
  const filtersInEffect = selectedDimensions.flatMap(({ key, label, choices }) => {
    const value = filters[key]
    return value ? [[label, choices.find((choice) => choice.value === value)?.label ?? value] as const] : []
  })

  function queueLink(overrides?: ReportFilters & { focus?: string }) {
    return `/complaints?${new URLSearchParams({ ...cohort, ...overrides })}`
  }

  return (
    <div className="workspace">
      <WorkspacePanel title={mode === 'administrator' ? 'Operational breakdown' : 'Complaint performance'}
        action={dashboard ? { label: 'Open analytics', to: `/analytics?${new URLSearchParams(cohort)}` } : undefined}>
        {dashboard && <p className="workspace-meta">These filters apply to the analysis below. The live workload above covers all currently visible complaints.</p>}
        <form className="workspace-filters workspace-queue-filters" key={JSON.stringify(cohort)} onSubmit={(event) => {
          event.preventDefault()
          const values = new URLSearchParams()
          for (const [key, value] of new FormData(event.currentTarget)) {
            if (typeof value === 'string' && value) values.set(key, value)
          }
          setParams(values)
        }}>
          <label>From ({timeZoneLabel()})<input type="date" name="from" className="form-input" required defaultValue={dateRange.from} /></label>
          <label>To ({timeZoneLabel()})<input type="date" name="to" className="form-input" required defaultValue={dateRange.to} /></label>
          {selectedDimensions.map(({ key, label, choices }) => (
            <div key={key} className="workspace-field">
              <label htmlFor={`report-filter-${key}`}>{label}</label>
              <select id={`report-filter-${key}`} name={key} className="form-input" defaultValue={filters[key] ?? ''}>
                <option value="">Any {label.toLowerCase()}</option>
                {choices.map((choice) => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                {filters[key] && !choices.some((choice) => choice.value === filters[key]) && (
                  <option value={filters[key]}>{filters[key]}</option>
                )}
              </select>
            </div>
          ))}
          <div className="flex flex-wrap gap-2">
            <button className="workspace-secondary" type="submit" disabled={report.isFetching}>Apply filters</button>
            {params.size > 0 && <button className="workspace-secondary" type="button" onClick={() => setParams({})}>Reset filters</button>}
            {!dashboard && <button className="workspace-secondary" type="button" disabled={report.isFetching} onClick={() => void report.refetch()}>
              <RefreshCw size={16} aria-hidden="true" />Refresh report
            </button>}
            {mode === 'reports' && <button className="workspace-primary" type="button" disabled={!data || report.isFetching}
              onClick={() => data && exportComplaintReport(organizationName, data, priorities, filtersInEffect)}>
              <Download size={16} aria-hidden="true" />Export CSV
            </button>}
          </div>
        </form>
        {options.isError && <WorkspaceError message="Some filter choices are unavailable." onRetry={() => void options.refetch()} error={options.error} />}
        {report.isError && <WorkspaceError message={reportError(report.error)} onRetry={() => void report.refetch()} error={report.error} />}
        {report.isPending && <Skeleton label="Loading reporting data…" variant="cards" rows={4} />}
        {data && <p className="workspace-meta">Submitted {data.from} to {data.to} ({timeZoneLabel(data.timeZone)}). Status, assignment and classification reflect the records at report time{data.asOf ? ` (${formatWorkspaceDate(data.asOf, true)})` : ''}.</p>}
      </WorkspacePanel>

      {data && (
        <>
          {!dashboard && <MetricCards metrics={[
            { label: 'Received', value: data.totalComplaints, detail: 'Complaints submitted in this period', to: queueLink() },
            { label: 'Open backlog', value: data.openComplaints, detail: 'Complaints in this period that are still open', to: queueLink({ focus: 'open' }) },
            { label: 'Resolved', value: data.currentlyResolvedComplaints, detail: 'Currently resolved and awaiting closure', to: queueLink({ focus: 'resolved' }) },
            { label: 'Closed', value: data.currentlyClosedComplaints, detail: 'Currently closed', to: queueLink({ focus: 'closed' }) },
          ]} />}
          {mode !== 'administrator' && <div className="workspace-grid">
            <WorkspacePanel title="Complaint submissions"><SubmissionTrend days={data.dailySubmissionTrend} /></WorkspacePanel>
            <WorkspacePanel title="Resolution performance">
              <dl className="workspace-performance">
                <div><dt>Resolution SLA compliance</dt><dd>{valueWithUnit(data.slaPerformance.resolution.compliancePercent, '%', 'No measured deadlines')}</dd></div>
                <div><dt>Average time to first resolution</dt><dd>{valueWithUnit(data.resolutionPerformance.averageHoursToFirstResolution, ' hours', 'No recorded resolutions')}</dd></div>
                <div><dt>Median time to first resolution</dt><dd>{valueWithUnit(data.resolutionPerformance.medianHoursToFirstResolution, ' hours', 'No recorded resolutions')}</dd></div>
              </dl>
              <p className="workspace-meta">Resolution time runs from submission to the first recorded resolution or closure. SLA compliance uses met and breached deadlines.</p>
            </WorkspacePanel>
          </div>}
          <div className="workspace-grid workspace-grid-equal">
            <WorkspacePanel title="By status"><Distribution items={data.byStatus.map(({ status, count }) => (
              { id: status, label: status, count, to: queueLink({ status }) }
            ))} /></WorkspacePanel>
            <WorkspacePanel title="Department workload">
              <p className="workspace-meta">Open complaints by their current department.</p>
              <Distribution items={data.byDepartment.filter((row) => row.openCount > 0).map((row) => {
                const departmentId = String(row.departmentId ?? 0)
                return { id: departmentId, label: row.departmentName ?? 'No department', count: row.openCount,
                  to: queueLink({ departmentId, focus: 'open' }) }
              })} />
            </WorkspacePanel>
            {mode !== 'administrator' && <WorkspacePanel title="By priority"><Distribution items={data.byPriority.map(({ priority, count }) => (
              { id: priority, label: priorityLabel(priorities, priority), count, to: queueLink({ priority }) }
            ))} /></WorkspacePanel>}
            {mode !== 'administrator' && <WorkspacePanel title="By category"><Distribution items={data.byCategory.map((row) => {
              const categoryId = String(row.categoryId ?? 0)
              return { id: categoryId, label: row.categoryName ?? 'No category', count: row.count, to: queueLink({ categoryId }) }
            })} /></WorkspacePanel>}
            {!dashboard && <WorkspacePanel title="Assigned workload">
              <p className="workspace-meta">Complaints currently assigned per handler within the selected cohort, including completed work.</p>
              <Distribution items={data.handlerWorkload.map((row) => {
                const handlerId = String(row.handlerUserId)
                return { id: handlerId, label: row.handlerName, count: row.assignedComplaints, to: queueLink({ handlerId }) }
              })} />
            </WorkspacePanel>}
            {!dashboard && <WorkspacePanel title="First response performance">
              <dl className="workspace-performance">
                <div><dt>Response SLA compliance</dt><dd>{valueWithUnit(data.slaPerformance.response.compliancePercent, '%', 'No measured deadlines')}</dd></div>
                <div><dt>Average time to first public response</dt><dd>{valueWithUnit(data.slaPerformance.averageHoursToFirstResponse, ' hours', 'No recorded responses')}</dd></div>
              </dl>
              <p className="workspace-meta">Response time is measured from the start of each tracked SLA cycle to its first public reply.</p>
            </WorkspacePanel>}
          </div>
        </>
      )}
    </div>
  )
}

function filterChoices(options: ReportFilterOptions | undefined, priorities: PriorityOption[] | undefined) {
  const choices = dimensions.map(([key, label, values, emptyLabel]) => ({
    key, label, choices: [{ value: '0', label: emptyLabel },
      ...(options?.[values] ?? []).map((item) => ({ value: String(item.id), label: item.name }))],
  }))
  return [
    ...choices,
    { key: 'priority' as const, label: 'Priority', choices: (options?.priorities ?? []).map((value) => ({ value, label: priorityLabel(priorities, value) })) },
    { key: 'status' as const, label: 'Status', choices: (options?.statuses ?? []).map((value) => ({ value, label: value })) },
  ]
}
