import { Link, useSearchParams } from 'react-router'
import { readReportFilters } from '../api/organization-reports'
import { OrganizationAnalytics } from '../components/OrganizationAnalytics'
import { DashboardHeader } from '../components/WorkspacePanels'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export default function ReportsPage({ mode = 'reports' }: { mode?: 'analytics' | 'reports' }) {
  const { activeOrganization } = useActiveOrganization()
  const [params] = useSearchParams()
  if (!activeOrganization) return null

  const filterQuery = new URLSearchParams(readReportFilters(params)).toString()
  const reports = mode === 'reports'
  return (
    <div className="workspace">
      <DashboardHeader title={reports ? 'Complaint reports' : 'Complaint analytics'} context={activeOrganization.name}
        description={reports ? 'Review and export the selected complaint cohort.' : 'Explore workload, submission trends, response times and resolution performance.'}>
        <Link className="workspace-header-secondary" to={`/${reports ? 'analytics' : 'reports'}?${filterQuery}`}>
          {reports ? 'Open analytics' : 'Open reports and export'}
        </Link>
      </DashboardHeader>
      <OrganizationAnalytics organizationId={activeOrganization.id} organizationName={activeOrganization.name} mode={mode} />
    </div>
  )
}
