# Reports and exports API

Owners and organization administrators only.

| Route | Purpose |
| --- | --- |
| `GET /api/organizations/{organizationId}/reports/filters` | The values that can be filtered on. |
| `GET /api/organizations/{organizationId}/reports/summary` | Counts and performance as JSON. |
| `GET /api/organizations/{organizationId}/reports/export?format=csv` | The same report as a file. `format` is `csv`, `xlsx` or `pdf`. |

Both the summary and the export accept `from` and `to` (dates, `yyyy-MM-dd`) and the filters `status`, `priority`, `departmentId`, `categoryId` and `handlerId`. An id of `0` means "unspecified" (for `handlerId`, "unassigned").

## Export behaviour

- The export applies the same permission and filter rules as the summary.
- CSV files start with a UTF-8 byte order mark. Cells that a spreadsheet could read as a formula are neutralised.
- The file is named `complaint-report-<from>-to-<to>.<format>`.
- Every export is recorded in the organization audit log (`ReportExported`) with the format, dates, filters and row count, never the contents.
- Limit: 20 exports a minute per account.
- The libraries used for Excel and PDF files and their licence conditions are in [EXPORT-LICENCES.md](EXPORT-LICENCES.md).
