import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { organizationSaveError, savePriorityOptions, type PriorityOption } from '../api/organization-profile'
import type { OrganizationMembership } from '../api/auth'
import { DashboardHeader, WorkspaceError, WorkspacePanel } from '../components/WorkspacePanels'
import { priorityOptionsKey, usePriorityOptions } from '../hooks/usePriorityOptions'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export default function OrganizationPrioritiesPage() {
  const { activeOrganization } = useActiveOrganization()
  return activeOrganization && <PriorityEditor key={activeOrganization.id} organization={activeOrganization} />
}

function PriorityEditor({ organization }: { organization: OrganizationMembership }) {
  const queryClient = useQueryClient()
  const query = usePriorityOptions(organization.id)
  const [draft, setDraft] = useState<PriorityOption[] | null>(null)
  const options = draft ?? query.data
  const save = useMutation({
    mutationFn: (changes: PriorityOption[]) => savePriorityOptions(organization.id, changes),
    onSuccess: async (saved) => {
      const key = priorityOptionsKey(organization.id)
      await queryClient.cancelQueries({ queryKey: key, exact: true })
      queryClient.setQueryData(key, saved)
      setDraft(null)
    },
  })

  function change(priority: PriorityOption['priority'], update: Partial<PriorityOption>) {
    if (!options) return
    setDraft(options.map((option) => option.priority === priority ? { ...option, ...update } : option))
    save.reset()
  }

  return (
    <div className="workspace">
      <DashboardHeader title="Complaint priorities" context={organization.name}
        description="Choose the labels, descriptions and order staff see when setting a complaint’s priority.">
        <Link to="/settings/setup" className="workspace-header-secondary">Organization setup</Link>
      </DashboardHeader>
      <WorkspacePanel title="Priority options">
        <p className="workspace-meta mb-4">Normal is the default for new complaints. Disabled levels stay on existing complaints and in reports.</p>
        {query.isError ? <WorkspaceError message="Unable to load priority options." onRetry={() => void query.refetch()} error={query.error} />
          : !options ? <p role="status" className="workspace-empty">Loading priority options…</p>
            : <form onSubmit={(event) => {
                event.preventDefault()
                if (draft && !save.isPending) save.mutate(draft)
              }}>
                <div className="grid gap-4 lg:grid-cols-2">
                  {options.map((option) => (
                    <fieldset key={option.priority} disabled={save.isPending} className="min-w-0 space-y-3 rounded-lg border border-slate-200 p-4">
                      <legend className={`workspace-priority workspace-priority-${option.priority.toLowerCase()}`}>{option.priority} level</legend>
                      <div className="workspace-field">
                        <label htmlFor={`priority-label-${option.priority}`}>Display name</label>
                        <input id={`priority-label-${option.priority}`} className="form-input" required maxLength={50} value={option.label} onChange={(event) => change(option.priority, { label: event.target.value })} />
                      </div>
                      <div className="workspace-field">
                        <label htmlFor={`priority-description-${option.priority}`}>Description</label>
                        <textarea id={`priority-description-${option.priority}`} className="form-input" rows={2} maxLength={250} value={option.description ?? ''} onChange={(event) => change(option.priority, { description: event.target.value })} />
                      </div>
                      <div className="workspace-field">
                        <label htmlFor={`priority-order-${option.priority}`}>Display position</label>
                        <select id={`priority-order-${option.priority}`} className="form-input" value={option.displayOrder} onChange={(event) => {
                          const position = Number(event.target.value)
                          setDraft(options.map((row) => {
                            if (row.priority === option.priority) return { ...row, displayOrder: position }
                            return row.displayOrder === position ? { ...row, displayOrder: option.displayOrder } : row
                          }))
                          save.reset()
                        }}>
                          {options.map((_, index) => <option key={index + 1}>{index + 1}</option>)}
                        </select>
                      </div>
                      <label className="flex items-center gap-2 pt-1 text-sm">
                        <input type="checkbox" checked={option.isActive} disabled={option.priority === 'Normal'} onChange={(event) => change(option.priority, { isActive: event.target.checked })} />
                        {option.priority === 'Normal' ? 'Always available for intake' : 'Available for assignment'}
                      </label>
                    </fieldset>
                  ))}
                </div>
                {save.isError && <p role="alert" className="workspace-error mt-3">{organizationSaveError(save.error, 'Unable to save priority options.')}</p>}
                {save.isSuccess && <p role="status" className="mt-3 text-sm text-emerald-800">Priority options saved.</p>}
                <button type="submit" className="workspace-primary mt-4" disabled={!draft || save.isPending}>
                  {save.isPending ? 'Saving…' : 'Save priorities'}
                </button>
              </form>}
      </WorkspacePanel>
    </div>
  )
}
