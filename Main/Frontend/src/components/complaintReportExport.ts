import { priorityLabel, type PriorityOption } from '../api/organization-profile'
import type { ReportSummary } from '../api/organization-reports'

function spreadsheetSafe(value: unknown): string {
  let text = value == null ? '' : String(value)
  if (/^[=+\-@＝＋－＠]/u.test(text.replace(/^[\s\p{Cc}]+/u, '')) || /^[\t\r\n]/.test(text)) text = `'${text}`
  return `"${text.replaceAll('"', '""')}"`
}

export function exportComplaintReport(
  organizationName: string, report: ReportSummary, priorities: PriorityOption[] | undefined,
  filters: Array<readonly [string, string]>,
) {
  const rows: Array<readonly unknown[]> = [
    ['Metric', 'Value'],
    ['Organization', organizationName],
    ['From UTC', report.from],
    ['To UTC', report.to],
    ['Definition', report.definition],
    ['Report generated at UTC', report.asOf],
    ...filters,
    ['Currently open complaints', report.openComplaints],
    ['Total complaints', report.totalComplaints],
    ['Unassigned complaints', report.unassignedComplaints],
    ['Currently resolved complaints', report.currentlyResolvedComplaints],
    ['Currently closed complaints', report.currentlyClosedComplaints],
    ['Ever resolved complaints', report.everResolvedComplaints],
    ['Reopened complaints', report.reopenedComplaints],
    ['Response compliance percent', report.slaPerformance.response.compliancePercent],
    ['Resolution compliance percent', report.slaPerformance.resolution.compliancePercent],
    ['Average hours to first response', report.slaPerformance.averageHoursToFirstResponse],
    ['Average hours to first resolution', report.resolutionPerformance.averageHoursToFirstResolution],
    ['Median hours to first resolution', report.resolutionPerformance.medianHoursToFirstResolution],
    [],
    ['Status', 'Count'],
    ...report.byStatus.map((item) => [item.status, item.count]),
    [],
    ['Priority', 'Count'],
    ...report.byPriority.map((item) => [priorityLabel(priorities, item.priority), item.count]),
    [],
    ['Category', 'Count'],
    ...report.byCategory.map((item) => [item.categoryName ?? 'Unspecified', item.count]),
    [],
    ['Department', 'Count', 'Open count'],
    ...report.byDepartment.map((item) => [item.departmentName ?? 'Unspecified', item.count, item.openCount]),
    [],
    ['Handler', 'Assigned complaints', 'Currently resolved', 'Currently closed'],
    ...report.handlerWorkload.map((item) => [item.handlerName, item.assignedComplaints, item.currentlyResolved, item.currentlyClosed]),
    [],
    ['Daily date', 'Submitted count'],
    ...report.dailySubmissionTrend.map((item) => [item.date, item.count]),
  ]

  const csv = '\ufeff' + rows.map((row) => row.map(spreadsheetSafe).join(',')).join('\r\n')
  const blob = new Blob([csv], { type: 'text/csv;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = `complaint-report-${report.from}-to-${report.to}.csv`
  link.click()
  URL.revokeObjectURL(url)
}
