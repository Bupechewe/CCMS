import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import {
  AlertCircle,
  ArrowLeft,
  MessageSquare,
  Send,
} from 'lucide-react'
import { Link, useParams } from 'react-router'
import { useComplaintDetail } from '../hooks/useComplaints'
import {
  useComplaintMessages,
  useCreateComplaintMessage,
  useUpdateComplaintPriority,
  useUpdateComplaintStatus,
} from '../hooks/useComplaintWorkflows'
import { priorityLabel } from '../api/organization-profile'
import { usePriorityOptions } from '../hooks/usePriorityOptions'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { getWorkspaceRole } from '../stores/organizations/workspaceRoles'
import ComplaintActivity from '../components/ComplaintActivity'
import ComplaintAttachments from '../components/ComplaintAttachments'
import ComplaintAssignment from '../components/ComplaintAssignment'

function formatDate(value: string | null): string {
  if (!value) return 'Not recorded'
  const date = new Date(value)
  return Number.isNaN(date.getTime())
    ? 'Unavailable'
    : new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function errorMessage(error: unknown, fallback: string): string {
  if (!axios.isAxiosError(error)) return fallback
  if (error.response?.status === 403) return 'You do not have permission to perform this action.'
  if (error.response?.status === 409) {
    const data = error.response.data as { message?: string } | undefined
    return data?.message ?? 'The action conflicts with the current complaint state.'
  }
  if (error.response?.status === 400) {
    const data = error.response.data as { message?: string } | undefined
    return data?.message ?? 'Please check the submitted information.'
  }
  return fallback
}

export default function ComplaintDetailPage() {
  const { complaintId: routeId } = useParams()
  const { activeOrganization } = useActiveOrganization()
  return <ComplaintDetail key={`${activeOrganization?.id}:${routeId}`} complaintId={Number(routeId)} />
}

type MessageType = 'PublicReply' | 'InternalNote' | 'ComplainantResponse'

function ComplaintDetail({ complaintId }: { complaintId: number }) {
  const queryClient = useQueryClient()
  const validId = Number.isInteger(complaintId) && complaintId > 0
  const { activeOrganization } = useActiveOrganization()

  const detail = useComplaintDetail(validId ? complaintId : null)
  const role = getWorkspaceRole(activeOrganization?.role)
  const priorityOptions = usePriorityOptions(validId && role !== 'none' && role !== 'complainant' ? activeOrganization?.id : undefined)
  const messages = useComplaintMessages(validId ? complaintId : null)
  const createMessage = useCreateComplaintMessage(validId ? complaintId : 0)
  const updatePriority = useUpdateComplaintPriority(validId ? complaintId : 0)
  const updateStatus = useUpdateComplaintStatus(validId ? complaintId : 0)

  const [messageBody, setMessageBody] = useState('')
  const [messageType, setMessageType] = useState<MessageType>('PublicReply')
  const [priority, setPriority] = useState('')
  const [priorityReason, setPriorityReason] = useState('')
  const [targetStateId, setTargetStateId] = useState('')
  const [statusReason, setStatusReason] = useState('')
  const [resolutionSummary, setResolutionSummary] = useState('')

  if (!validId) {
    return <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-5 text-red-700">Invalid complaint identifier.</div>
  }

  if (detail.isPending) return <div role="status" className="text-sm text-slate-600">Loading complaint details...</div>

  if (detail.isError) {
    return (
      <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-5">
        <div className="flex gap-3 text-red-700"><AlertCircle size={20} aria-hidden="true" /><div><h1 className="font-semibold">Unable to load complaint</h1><p className="mt-1 text-sm">The complaint may be unavailable or outside your permissions.</p></div></div>
      </div>
    )
  }

  const complaint = detail.data
  const personal = role === 'complainant'
  const availablePriorities = priorityOptions.data?.filter((option) => option.isActive && option.priority !== complaint.priority) ?? []
  const selectedPriority = availablePriorities.find((option) => option.priority === priority)
  const transition = complaint.allowedTransitions.find((option) => String(option.stateId) === targetStateId)
  const needsResolution = transition?.lifecycleStage === 'Resolved'
  const needsReason = transition?.requiresReason === true
  const messageTypes: Array<{ value: MessageType; label: string }> = []
  if (complaint.canWriteStaffMessages) {
    messageTypes.push(
      { value: 'PublicReply', label: 'Public reply · visible to the complainant' },
      { value: 'InternalNote', label: 'Internal note · staff only' },
    )
  }
  if (complaint.canWriteOwnMessages) {
    messageTypes.push({ value: 'ComplainantResponse', label: 'Complainant response' })
  }
  const selectedMessageType = messageTypes.find((type) => type.value === messageType)?.value ?? messageTypes[0]?.value

  function submitMessage() {
    if (!messageBody.trim() || !selectedMessageType) return
    createMessage.mutate(
      { body: messageBody.trim(), messageType: selectedMessageType },
      { onSuccess: () => setMessageBody('') },
    )
  }

  function submitPriority() {
    if (!selectedPriority) return
    updatePriority.mutate(
      { priority: selectedPriority.priority, reason: priorityReason.trim() || undefined },
      {
        onSuccess: () => {
          setPriority('')
          setPriorityReason('')
        },
        onError: () => void priorityOptions.refetch(),
      },
    )
  }

  function submitStatus() {
    if (!transition) return
    updateStatus.mutate({
      targetStateId: transition.stateId,
      reason: statusReason.trim() || undefined,
      resolutionSummary: needsResolution ? resolutionSummary.trim() : undefined,
    }, {
      onSuccess: () => {
        setTargetStateId('')
        setStatusReason('')
        setResolutionSummary('')
      },
    })
  }

  return (
    <div className="mx-auto max-w-6xl space-y-6">
      <Link to={personal ? '/my-complaints' : '/complaints'} className="inline-flex items-center gap-2 text-sm font-medium text-slate-600 hover:text-indigo-700">
        <ArrowLeft size={16} aria-hidden="true" /> Back to complaints
      </Link>

      <header className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p className="text-sm font-medium text-indigo-700">{complaint.publicReference ?? `Complaint #${complaint.id}`}</p>
            <h1 className="mt-2 text-3xl font-semibold tracking-tight text-slate-900">{complaint.subject}</h1>
          </div>
          <div className="flex flex-wrap gap-2">
            <span className="rounded-full bg-slate-100 px-3 py-1 text-xs font-semibold text-slate-700">{complaint.status}</span>
            <span className={`workspace-priority workspace-priority-${complaint.priority.toLowerCase()}`}>{priorityLabel(priorityOptions.data, complaint.priority)}</span>
          </div>
        </div>
        <p className="mt-5 max-w-4xl whitespace-pre-wrap text-sm leading-6 text-slate-600">{complaint.description}</p>
        <dl className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Submitted</dt><dd className="mt-1 text-sm text-slate-800">{formatDate(complaint.submittedAt)}</dd></div>
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Assigned to</dt><dd className="mt-1 text-sm text-slate-800">{complaint.assignedTo ?? 'Unassigned'}</dd></div>
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Workflow state</dt><dd className="mt-1 text-sm text-slate-800">{complaint.workflowState ?? 'Unconfigured'}</dd></div>
          <div><dt className="text-xs font-semibold uppercase text-slate-500">Last updated</dt><dd className="mt-1 text-sm text-slate-800">{formatDate(complaint.updatedAt)}</dd></div>
        </dl>
      </header>

      {(complaint.canChangePriority || complaint.canTransition) && (
        <section className="grid gap-6 lg:grid-cols-2">
          {complaint.canChangePriority && <div className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
            <h2 className="font-semibold text-slate-900">Change priority</h2>
            <div className="mt-4 grid gap-3 sm:grid-cols-2">
              <div>
                <label htmlFor="priority" className="mb-2 block text-sm font-medium text-slate-700">Priority</label>
                <select id="priority" value={selectedPriority?.priority ?? ''} onChange={(event) => setPriority(event.target.value)}
                  disabled={priorityOptions.isError || availablePriorities.length === 0 || updatePriority.isPending}
                  aria-describedby={selectedPriority?.description ? 'priority-description' : undefined} className="form-input">
                  <option value="">Select priority</option>
                  {availablePriorities.map((option) => <option key={option.priority} value={option.priority}>{option.label}</option>)}
                </select>
                {selectedPriority?.description && <p id="priority-description" className="workspace-meta mt-1">{selectedPriority.description}</p>}
              </div>
              <div>
                <label htmlFor="priorityReason" className="mb-2 block text-sm font-medium text-slate-700">Reason</label>
                <input id="priorityReason" value={priorityReason} onChange={(event) => setPriorityReason(event.target.value)} className="form-input" maxLength={500} />
              </div>
            </div>
            {updatePriority.isError && <p role="alert" className="mt-3 text-sm text-red-600">{errorMessage(updatePriority.error, 'Unable to change priority.')}</p>}
            {priorityOptions.isError
              ? <p role="alert" className="workspace-error mt-3">Unable to load priority options. <button type="button" className="workspace-link" onClick={() => void priorityOptions.refetch()}>Retry</button></p>
              : priorityOptions.isPending ? <p role="status" className="workspace-meta mt-3">Loading priority options…</p>
                : !availablePriorities.length && <p className="workspace-meta mt-3">No other priorities are available.</p>}
            <button type="button" onClick={submitPriority} disabled={!selectedPriority || priorityOptions.isError || updatePriority.isPending} className="primary-button mt-4">{updatePriority.isPending ? 'Saving...' : 'Update priority'}</button>
          </div>}

          {complaint.canTransition && <div className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
            <h2 className="font-semibold text-slate-900">Workflow action</h2>
            {complaint.allowedTransitions.length === 0 ? (
              <p className="mt-3 text-sm text-slate-600">There are no available transitions for this complaint.</p>
            ) : (
              <>
                <div className="mt-4 grid gap-3">
                  <div>
                    <label htmlFor="targetStatus" className="mb-2 block text-sm font-medium text-slate-700">Target workflow state</label>
                    <select id="targetStatus" value={targetStateId} onChange={(event) => setTargetStateId(event.target.value)} className="form-input">
                      <option value="">Select a state</option>
                      {complaint.allowedTransitions.map((option) => <option key={option.stateId} value={option.stateId}>{option.name}</option>)}
                    </select>
                  </div>
                  {needsResolution && <div><label htmlFor="resolutionSummary" className="mb-2 block text-sm font-medium text-slate-700">Resolution summary (required)</label><textarea id="resolutionSummary" value={resolutionSummary} onChange={(event) => setResolutionSummary(event.target.value)} className="form-input min-h-24" maxLength={4000} required /></div>}
                  <div><label htmlFor="statusReason" className="mb-2 block text-sm font-medium text-slate-700">{needsReason ? 'Reason for reopening (required)' : 'Reason (optional)'}</label><input id="statusReason" value={statusReason} onChange={(event) => setStatusReason(event.target.value)} className="form-input" maxLength={500} required={needsReason} /></div>
                </div>
                <button type="button" onClick={submitStatus} disabled={!transition || (needsReason && !statusReason.trim()) || (needsResolution && !resolutionSummary.trim()) || updateStatus.isPending} className="primary-button mt-4">
                  {updateStatus.isPending ? 'Applying...' : 'Apply action'}
                </button>
              </>
            )}
            {updateStatus.isError && <p role="alert" className="mt-3 text-sm text-red-600">{errorMessage(updateStatus.error, 'Unable to change workflow state.')}</p>}
          </div>}
        </section>
      )}

      <section className="rounded-2xl border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-100 px-6 py-5"><h2 className="flex items-center gap-2 font-semibold text-slate-900"><MessageSquare size={18} aria-hidden="true" />Communication</h2></div>
        <div className="px-6 py-5">
          {messages.isPending ? <p role="status" className="text-sm text-slate-500">Loading messages...</p> : messages.isError ? <p role="alert" className="text-sm text-red-600">Unable to load communication.</p> : messages.data.length === 0 ? <p className="text-sm text-slate-500">No communication recorded.</p> : (
            <ol className="space-y-4">{messages.data.map((message) => (
              <li key={message.id} className={message.messageType === 'InternalNote' ? 'rounded-xl border border-amber-200 bg-amber-50 p-4' : 'rounded-xl border border-slate-200 p-4'}>
                <div className="flex flex-wrap justify-between gap-2"><p className="text-sm font-semibold text-slate-800">{message.author ?? 'Guest or complainant'}</p><p className="text-xs text-slate-500">{message.messageType === 'InternalNote' ? 'Internal note · staff only' : message.messageType === 'PublicReply' ? 'Public reply' : 'Complainant response'} · {formatDate(message.createdAt)}</p></div>
                <p className="mt-3 whitespace-pre-wrap text-sm leading-6 text-slate-700">{message.body}</p>
              </li>
            ))}</ol>
          )}

          {selectedMessageType && <div className="mt-6 border-t border-slate-100 pt-5">
            <label htmlFor="messageType" className="mb-2 block text-sm font-medium text-slate-700">Message type</label>
            <select id="messageType" value={selectedMessageType} onChange={(event) => setMessageType(event.target.value as MessageType)} className="form-input max-w-xs">
              {messageTypes.map((type) => <option key={type.value} value={type.value}>{type.label}</option>)}
            </select>
            <label htmlFor="messageBody" className="mt-4 mb-2 block text-sm font-medium text-slate-700">Message</label>
            <textarea id="messageBody" value={messageBody} onChange={(event) => setMessageBody(event.target.value)} maxLength={5000} className="form-input min-h-28" />
            {createMessage.isError && <p role="alert" className="mt-3 text-sm text-red-600">{errorMessage(createMessage.error, 'Unable to send message.')}</p>}
            <button type="button" onClick={submitMessage} disabled={!messageBody.trim() || createMessage.isPending} className="primary-button mt-4">{createMessage.isPending ? 'Sending...' : 'Send message'}<Send size={16} aria-hidden="true" /></button>
          </div>}
        </div>
      </section>

      {activeOrganization && complaint.canWriteStaffMessages && (
        <ComplaintActivity organizationId={activeOrganization.id} complaintId={complaintId} />
      )}
      {personal && complaint.publicReference && (
        <Link className="workspace-link" to={`/public/complaints/${encodeURIComponent(complaint.publicReference)}/track?mode=registered`}>
          View public updates and replies
        </Link>
      )}

      {activeOrganization && (
        <ComplaintAssignment
          organizationId={activeOrganization.id}
          complaintId={complaintId}
          assignedToUserId={complaint.assignedToUserId}
          assignedTo={complaint.assignedTo}
          canManage={complaint.canAssign}
          onChanged={() => {
            void detail.refetch()
            void queryClient.invalidateQueries({ queryKey: ['organization', activeOrganization.id] })
          }}
        />
      )}

      {activeOrganization && (
        <ComplaintAttachments
          scope={{ kind: 'staff', organizationId: activeOrganization.id, complaintId }}
          canManageInternal={complaint.canWriteStaffMessages}
          onChanged={() => void queryClient.invalidateQueries({
            queryKey: ['organization', activeOrganization.id, 'complaint-activity', complaintId],
          })}
        />
      )}
    </div>
  )
}
