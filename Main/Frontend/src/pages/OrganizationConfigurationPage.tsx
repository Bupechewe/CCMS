import { useEffect, useState } from 'react'
import axios from 'axios'
import { Link } from 'react-router'
import { Clock3, RefreshCw } from 'lucide-react'
import ConfigurationTable from '../components/ConfigurationTable'
import {
  createCategory,
  createDepartment,
  getCategories,
  getDepartments,
  getSlaPolicy,
  updateCategory,
  updateDepartment,
  updateSlaPolicy,
  type ConfigurationItem,
  type SlaPolicy,
} from '../api/organization-configuration'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export default function OrganizationConfigurationPage() {
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id
  const [departments, setDepartments] = useState<ConfigurationItem[]>([])
  const [categories, setCategories] = useState<ConfigurationItem[]>([])
  const [sla, setSla] = useState<SlaPolicy | null>(null)
  const [responseMinutes, setResponseMinutes] = useState('')
  const [resolutionMinutes, setResolutionMinutes] = useState('')
  const [slaActive, setSlaActive] = useState(true)
  const [loading, setLoading] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [success, setSuccess] = useState<string | null>(null)

  async function load() {
    if (!organizationId) return
    setLoading(true)
    setError(null)
    try {
      const [departmentRows, categoryRows] = await Promise.all([
        getDepartments(organizationId),
        getCategories(organizationId),
      ])
      setDepartments(departmentRows)
      setCategories(categoryRows)

      try {
        const policy = await getSlaPolicy(organizationId)
        setSla(policy)
        setResponseMinutes(String(policy.responseTargetMinutes))
        setResolutionMinutes(String(policy.resolutionTargetMinutes))
        setSlaActive(policy.isActive)
      } catch (caught) {
        if (!axios.isAxiosError(caught) || caught.response?.status !== 404) {
          throw caught
        }
      }
    } catch (caught) {
      if (axios.isAxiosError(caught) && caught.response?.status === 403) {
        setError('Your organization role does not permit configuration changes.')
      } else {
        setError('Organization configuration could not be loaded.')
      }
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    if (!organizationId) return

    void Promise.resolve().then(async () => {
      setLoading(true)
      setError(null)
      try {
        const [departmentRows, categoryRows] = await Promise.all([
          getDepartments(organizationId),
          getCategories(organizationId),
        ])
        setDepartments(departmentRows)
        setCategories(categoryRows)

        try {
          const policy = await getSlaPolicy(organizationId)
          setSla(policy)
          setResponseMinutes(String(policy.responseTargetMinutes))
          setResolutionMinutes(String(policy.resolutionTargetMinutes))
          setSlaActive(policy.isActive)
        } catch (caught) {
          if (!axios.isAxiosError(caught) || caught.response?.status !== 404) throw caught
        }
      } catch (caught) {
        if (axios.isAxiosError(caught) && caught.response?.status === 403) {
          setError('Your organization role does not permit configuration changes.')
        } else {
          setError('Organization configuration could not be loaded.')
        }
      } finally {
        setLoading(false)
      }
    })
  }, [organizationId])

  async function saveSla() {
    if (!organizationId) return
    const response = Number(responseMinutes)
    const resolution = Number(resolutionMinutes)
    if (!Number.isInteger(response) || response < 1 || response > 525600 || !Number.isInteger(resolution) || resolution < response || resolution > 525600) {
      setError('Response and resolution targets must be valid UTC-minute limits, with resolution at least equal to response.')
      return
    }

    setBusy(true)
    setError(null)
    setSuccess(null)
    try {
      const policy = await updateSlaPolicy(organizationId, response, resolution, slaActive)
      setSla(policy)
      setResponseMinutes(String(policy.responseTargetMinutes))
      setResolutionMinutes(String(policy.resolutionTargetMinutes))
      setSuccess('SLA policy saved.')
    } catch (caught) {
      if (axios.isAxiosError(caught) && caught.response?.data) {
        const data = caught.response.data as { message?: string }
        setError(data.message ?? 'Unable to save the SLA policy.')
      } else {
        setError('Unable to save the SLA policy.')
      }
    } finally {
      setBusy(false)
    }
  }

  if (!activeOrganization) {
    return <div className="rounded-xl border border-slate-200 bg-white p-6 text-sm text-slate-600">Select an organization to manage configuration.</div>
  }

  return (
    <div className="mx-auto max-w-6xl space-y-6">
      <Link to="/settings/setup" className="workspace-link">Back to organization setup</Link>
      <header className="flex flex-wrap items-end justify-between gap-4"><div><p className="text-sm font-medium text-indigo-700">Organization configuration</p><h1 className="mt-2 text-3xl font-semibold tracking-tight text-slate-900">Departments, categories and SLA</h1><p className="mt-2 text-sm text-slate-600">Configure {activeOrganization.name} complaint options.</p></div><button type="button" onClick={() => void load()} disabled={loading} className="inline-flex items-center gap-2 rounded-lg border border-slate-200 bg-white px-3 py-2 text-sm font-medium text-slate-700"><RefreshCw size={16} aria-hidden="true" />Refresh</button></header>

      {error && <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-4 text-sm text-red-700">{error}</div>}
      {success && <div role="status" className="rounded-xl border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-800">{success}</div>}

      {organizationId && (
        <>
          <ConfigurationTable
            title="Departments"
            items={departments}
            loading={loading}
            onCreate={async (request) => {
              await createDepartment(organizationId, request)
              await load()
            }}
            onUpdate={async (id, request) => {
              await updateDepartment(organizationId, id, request)
              await load()
            }}
          />

          <ConfigurationTable
            title="Categories"
            items={categories}
            loading={loading}
            onCreate={async (request) => {
              await createCategory(organizationId, request)
              await load()
            }}
            onUpdate={async (id, request) => {
              await updateCategory(organizationId, id, request)
              await load()
            }}
          />

          <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
            <div className="flex items-center gap-3"><div className="rounded-xl bg-indigo-50 p-2.5 text-indigo-700"><Clock3 size={20} aria-hidden="true" /></div><div><h2 className="font-semibold text-slate-900">SLA policy</h2><p className="text-sm text-slate-500">Targets are measured in UTC calendar minutes.</p></div></div>
            <div className="mt-5 grid gap-4 sm:grid-cols-3">
              <div><label htmlFor="response-target" className="mb-2 block text-sm font-medium text-slate-700">Response target (minutes)</label><input id="response-target" type="number" min="1" max="525600" value={responseMinutes} onChange={(event) => setResponseMinutes(event.target.value)} className="form-input" /></div>
              <div><label htmlFor="resolution-target" className="mb-2 block text-sm font-medium text-slate-700">Resolution target (minutes)</label><input id="resolution-target" type="number" min="1" max="525600" value={resolutionMinutes} onChange={(event) => setResolutionMinutes(event.target.value)} className="form-input" /></div>
              <label className="flex items-center gap-2 self-end pb-3 text-sm font-medium text-slate-700"><input type="checkbox" checked={slaActive} onChange={(event) => setSlaActive(event.target.checked)} />Policy active</label>
            </div>
            <button type="button" disabled={busy} onClick={() => void saveSla()} className="primary-button mt-5">{busy ? 'Saving...' : 'Save SLA policy'}</button>
            {sla && <p className="mt-3 text-xs text-slate-500">Stored target: {sla.responseTargetMinutes} response / {sla.resolutionTargetMinutes} resolution minutes.</p>}
          </section>
        </>
      )}
    </div>
  )
}
