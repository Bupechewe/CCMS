import { useState } from 'react'
import { Download } from 'lucide-react'
import { downloadOrganizationReport, type ReportFilters, type ReportFormat } from '../api/organization-reports'
import { apiError, refusalMessage } from '../api/api-error'
import { errorReference, useToast } from './ui'

const formats: Array<[ReportFormat, string]> = [['csv', 'CSV'], ['xlsx', 'Excel'], ['pdf', 'PDF']]

/** The server builds, checks and records each file; this only asks for it and saves it. */
export function ReportExportButtons({ organizationId, filters, disabled }: {
  organizationId: number
  filters: ReportFilters & { from: string; to: string }
  disabled: boolean
}) {
  const [working, setWorking] = useState<ReportFormat>()
  const toast = useToast()

  async function exportReport(format: ReportFormat) {
    setWorking(format)
    try {
      const file = await downloadOrganizationReport(organizationId, format, filters)
      const url = URL.createObjectURL(file)
      const link = document.createElement('a')
      link.href = url
      link.download = `complaint-report-${filters.from}-to-${filters.to}.${format}`
      link.click()
      URL.revokeObjectURL(url)
      toast.success('Your report is ready.')
    } catch (error) {
      toast.error(apiError(error)?.status === 403
        ? 'Your role does not allow exporting this report.'
        : refusalMessage(error, 'Unable to export the report.'), errorReference(error))
    } finally {
      setWorking(undefined)
    }
  }

  return <>
    {formats.map(([format, label]) => (
      <button key={format} type="button" className={format === 'csv' ? 'workspace-primary' : 'workspace-secondary'}
        disabled={disabled || working !== undefined} aria-busy={working === format || undefined}
        onClick={() => void exportReport(format)}>
        <Download size={16} aria-hidden="true" />{working === format ? 'Preparing...' : `Export ${label}`}
      </button>
    ))}
  </>
}
