import { useEffect, useState } from 'react'
import axios from 'axios'
import { UserRound } from 'lucide-react'
import { useToast } from './ui'
import { getOrganizationMembers, updateComplaintAssignment } from '../api/complaint-workflows'

interface Props {
  organizationId: number
  complaintId: number
  assignedToUserId: number | null
  assignedTo: string | null
  canManage: boolean
  onChanged: () => void
}

export default function ComplaintAssignment({
  organizationId,
  complaintId,
  assignedToUserId,
  assignedTo,
  canManage,
  onChanged,
}: Props) {
  const [handlers, setHandlers] = useState<Array<{ userId: number; fullName: string }>>([])
  const [selectedUserId, setSelectedUserId] = useState<string>(assignedToUserId?.toString() ?? '')
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const toast = useToast()
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!canManage) return
    void Promise.resolve().then(async () => {
      try {
        const members = await getOrganizationMembers(organizationId)
        setHandlers(members
          .filter((member) => member.isActive && member.role === 'ComplaintHandler')
          .map((member) => ({ userId: member.userId, fullName: member.fullName })))
      } catch {
        setError('Handler options could not be loaded.')
      }
    })
  }, [organizationId, canManage])

  async function saveAssignment() {
    setBusy(true)
    setError(null)
    try {
      await updateComplaintAssignment(
        organizationId,
        complaintId,
        selectedUserId ? Number(selectedUserId) : null,
        reason.trim() || undefined,
      )
      setReason('')
      toast.success('Assignment updated.')
      onChanged()
    } catch (caught) {
      if (axios.isAxiosError(caught) && caught.response?.data) {
        const data = caught.response.data as { message?: string }
        setError(data.message ?? 'The assignment could not be updated.')
      } else {
        setError('The assignment could not be updated.')
      }
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
      <div className="flex items-center gap-2"><UserRound size={18} className="text-link" aria-hidden="true" /><h2 className="font-semibold text-slate-900">Assignment</h2></div>
      <p className="mt-2 text-sm text-slate-600">Current assignee: <strong className="text-slate-800">{assignedTo ?? 'Unassigned'}</strong></p>
      {!canManage ? (
        <p className="mt-4 text-sm text-slate-500">This account cannot change complaint assignments.</p>
      ) : (
        <div className="mt-4 grid gap-3 sm:grid-cols-[1fr_1fr]">
          <div><label htmlFor="assignee" className="mb-2 block text-sm font-medium text-slate-700">Complaint handler</label><select id="assignee" value={selectedUserId} onChange={(event) => setSelectedUserId(event.target.value)} className="form-input"><option value="">Unassigned</option>{handlers.map((handler) => <option key={handler.userId} value={handler.userId}>{handler.fullName}</option>)}</select></div>
          <div><label htmlFor="assignment-reason" className="mb-2 block text-sm font-medium text-slate-700">Reason</label><input id="assignment-reason" value={reason} onChange={(event) => setReason(event.target.value)} maxLength={500} className="form-input" /></div>
          {error && <div role="alert" className="sm:col-span-2 rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700">{error}</div>}
          <button type="button" disabled={busy || selectedUserId === (assignedToUserId?.toString() ?? '')} onClick={() => void saveAssignment()} className="primary-button sm:w-fit">{busy ? 'Saving...' : 'Update assignment'}</button>
        </div>
      )}
    </section>
  )
}
