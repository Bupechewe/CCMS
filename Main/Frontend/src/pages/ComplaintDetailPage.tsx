import { useState } from 'react'
import { ReferenceCode, Skeleton, Tabs, useToast, usePageTitle } from '../components/ui'
import { useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import {
  AlertCircle,
  ArrowLeft,
  Send,
} from 'lucide-react'
import { Link, useParams } from 'react-router'
import { useLiveComplaint } from '../features/live/live-context'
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

import { DEFAULT_TIME_ZONE } from '../config/timeZone'
import { parseWorkspaceDate } from '../components/workspaceDate'
import { ErrorReference } from '../components/ui/ErrorReference'

function formatDate(value: string | null): string {
  if (!value) return 'Not recorded'
  const date = parseWorkspaceDate(value)
  return Number.isNaN(date.getTime())
    ? 'Unavailable'
    : new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: DEFAULT_TIME_ZONE }).format(date)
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
  const liveVersion = useLiveComplaint(activeOrganization?.id, validId ? complaintId : undefined)
  const createMessage = useCreateComplaintMessage(validId ? complaintId : 0)
  const updatePriority = useUpdateComplaintPriority(validId ? complaintId : 0)
  const updateStatus = useUpdateComplaintStatus(validId ? complaintId : 0)

  const toast = useToast()
  const [messageBody, setMessageBody] = useState('')
  const [messageType, setMessageType] = useState<MessageType>('PublicReply')
  const [priority, setPriority] = useState('')
  const [priorityReason, setPriorityReason] = useState('')
  const [targetStateId, setTargetStateId] = useState('')
  const [statusReason, setStatusReason] = useState('')
  const [resolutionSummary, setResolutionSummary] = useState('')
  const [tabId, setTabId] = useState('conversation')
  usePageTitle(detail.data?.subject ?? 'Complaint')

  if (!validId) {
    return <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-5 text-red-700">Invalid complaint identifier.</div>
  }

  if (detail.isPending) return <Skeleton label="Loading complaint details..." rows={6} />

  // A failed background refresh keeps what is on screen, unless access to the complaint has ended.
  const accessEnded = axios.isAxiosError(detail.error) && [403, 404].includes(detail.error.response?.status ?? 0)
  if (detail.isError && (!detail.data || accessEnded)) {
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
      { onSuccess: () => { setMessageBody(''); toast.success('Message sent.') } },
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
          toast.success('Priority updated.')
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
        toast.success('Action applied.')
        setResolutionSummary('')
      },
    })
  }

  const detailTabs = [
    { id: 'conversation', label: 'Conversation' },
    ...(activeOrganization ? [{ id: 'files', label: 'Files' }] : []),
    ...(activeOrganization && complaint.canWriteStaffMessages ? [{ id: 'history', label: 'History' }] : []),
  ]
  const currentTab = detailTabs.some((tab) => tab.id === tabId) ? tabId : 'conversation'
  const reference = complaint.publicReference ?? `Complaint #${complaint.id}`

  return (
    <div className="workspace">
      <Link to={personal ? '/my-complaints' : '/complaints'} className="workspace-link">
        <ArrowLeft size={16} aria-hidden="true" /> Back to complaints
      </Link>

      <header className="workspace-heading">
        <div>
          <p className="workspace-heading-context">
            {complaint.publicReference ? <ReferenceCode reference={complaint.publicReference} /> : reference}
            <span> · Submitted {formatDate(complaint.submittedAt)}</span>
          </p>
          <h1>{complaint.subject}</h1>
        </div>
      </header>

      <section className="ui-card detail-summary" aria-label="Complaint summary">
        <dl className="detail-facts">
          <div><dt>Status</dt><dd><span className="ui-badge">{complaint.status}</span></dd></div>
          <div><dt>Priority</dt><dd><span className={`workspace-priority workspace-priority-${complaint.priority.toLowerCase()}`}>{priorityLabel(priorityOptions.data, complaint.priority)}</span></dd></div>
          <div><dt>Assigned to</dt><dd>{complaint.assignedTo ?? 'Unassigned'}</dd></div>
          <div><dt>Workflow state</dt><dd>{complaint.workflowState ?? 'Unconfigured'}</dd></div>
          <div><dt>Last updated</dt><dd>{formatDate(complaint.updatedAt)}</dd></div>
        </dl>
        <p className="detail-description">{complaint.description}</p>
      </section>

      <div className="detail-layout">
        <section className="ui-card detail-main" aria-label="Complaint conversation, files and history">
          <Tabs tabs={detailTabs} value={currentTab} onChange={setTabId} label="Complaint sections" />

          {currentTab === 'conversation' && <div role="tabpanel" aria-label="Conversation" className="detail-panel">
            <h2 className="sr-only">Communication</h2>
            {messages.isPending ? <Skeleton label="Loading messages..." rows={3} /> : messages.isError ? <p role="alert" className="workspace-error">Unable to load communication.</p> : messages.data.length === 0 ? <p className="workspace-empty">No communication recorded.</p> : (
              <ol className="detail-messages">{messages.data.map((message) => (
                <li key={message.id} className={message.messageType === 'InternalNote' ? 'detail-message detail-message-internal' : 'detail-message'}>
                  <div className="detail-message-head"><strong>{message.author ?? 'Guest or complainant'}</strong><span>{message.messageType === 'InternalNote' ? 'Internal note · staff only' : message.messageType === 'PublicReply' ? 'Public reply' : 'Complainant response'} · {formatDate(message.createdAt)}</span></div>
                  <p>{message.body}</p>
                </li>
              ))}</ol>
            )}

            {selectedMessageType && <div className="detail-compose">
              <label htmlFor="messageType" className="detail-label">Message type</label>
              <select id="messageType" value={selectedMessageType} onChange={(event) => setMessageType(event.target.value as MessageType)} className="form-input max-w-sm">
                {messageTypes.map((type) => <option key={type.value} value={type.value}>{type.label}</option>)}
              </select>
              <label htmlFor="messageBody" className="detail-label">Message</label>
              <textarea id="messageBody" value={messageBody} onChange={(event) => setMessageBody(event.target.value)} maxLength={5000} className="form-input min-h-28" />
              {createMessage.isError && <p role="alert" className="workspace-error">{errorMessage(createMessage.error, 'Unable to send message.')}<ErrorReference error={createMessage.error} /></p>}
              <button type="button" onClick={submitMessage} disabled={!messageBody.trim() || createMessage.isPending} className="primary-button">{createMessage.isPending ? 'Sending...' : 'Send message'}<Send size={16} aria-hidden="true" /></button>
            </div>}
          </div>}

          {currentTab === 'files' && activeOrganization && <div role="tabpanel" aria-label="Files" className="detail-panel">
            <ComplaintAttachments
              scope={{ kind: 'staff', organizationId: activeOrganization.id, complaintId }}
              canManageInternal={complaint.canWriteStaffMessages}
              liveVersion={liveVersion}
              onChanged={() => void queryClient.invalidateQueries({
                queryKey: ['organization', activeOrganization.id, 'complaint-activity', complaintId],
              })}
            />
          </div>}

          {currentTab === 'history' && activeOrganization && complaint.canWriteStaffMessages && <div role="tabpanel" aria-label="History" className="detail-panel">
            <ComplaintActivity organizationId={activeOrganization.id} complaintId={complaintId} />
          </div>}

          {personal && complaint.publicReference && (
            <Link className="workspace-link" to={`/public/complaints/${encodeURIComponent(complaint.publicReference)}/track?mode=registered`}>
              View public updates and replies
            </Link>
          )}
        </section>

        <aside className="detail-actions" aria-label="Actions">
          {complaint.canChangePriority && <div className="ui-card detail-action-card">
            <h2>Change priority</h2>
            <div className="detail-stack">
              <div>
                <label htmlFor="priority" className="detail-label">Priority</label>
                <select id="priority" value={selectedPriority?.priority ?? ''} onChange={(event) => setPriority(event.target.value)}
                  disabled={priorityOptions.isError || availablePriorities.length === 0 || updatePriority.isPending}
                  aria-describedby={selectedPriority?.description ? 'priority-description' : undefined} className="form-input">
                  <option value="">Select priority</option>
                  {availablePriorities.map((option) => <option key={option.priority} value={option.priority}>{option.label}</option>)}
                </select>
                {selectedPriority?.description && <p id="priority-description" className="workspace-meta mt-1">{selectedPriority.description}</p>}
              </div>
              <div>
                <label htmlFor="priorityReason" className="detail-label">Reason</label>
                <input id="priorityReason" value={priorityReason} onChange={(event) => setPriorityReason(event.target.value)} className="form-input" maxLength={500} />
              </div>
            </div>
            {updatePriority.isError && <p role="alert" className="workspace-error">{errorMessage(updatePriority.error, 'Unable to change priority.')}<ErrorReference error={updatePriority.error} /></p>}
            {priorityOptions.isError
              ? <p role="alert" className="workspace-error">Unable to load priority options. <button type="button" className="workspace-link" onClick={() => void priorityOptions.refetch()}>Retry</button></p>
              : priorityOptions.isPending ? <p role="status" className="workspace-meta">Loading priority options…</p>
                : !availablePriorities.length && <p className="workspace-meta">No other priorities are available.</p>}
            <button type="button" onClick={submitPriority} disabled={!selectedPriority || priorityOptions.isError || updatePriority.isPending} className="primary-button">{updatePriority.isPending ? 'Saving...' : 'Update priority'}</button>
          </div>}

          {complaint.canTransition && <div className="ui-card detail-action-card">
            <h2>Workflow action</h2>
            {complaint.allowedTransitions.length === 0 ? (
              <p className="workspace-meta">There are no available transitions for this complaint.</p>
            ) : (
              <>
                <div className="detail-stack">
                  <div>
                    <label htmlFor="targetStatus" className="detail-label">Target workflow state</label>
                    <select id="targetStatus" value={targetStateId} onChange={(event) => setTargetStateId(event.target.value)} className="form-input">
                      <option value="">Select a state</option>
                      {complaint.allowedTransitions.map((option) => <option key={option.stateId} value={option.stateId}>{option.name}</option>)}
                    </select>
                  </div>
                  {needsResolution && <div><label htmlFor="resolutionSummary" className="detail-label">Resolution summary (required)</label><textarea id="resolutionSummary" value={resolutionSummary} onChange={(event) => setResolutionSummary(event.target.value)} className="form-input min-h-24" maxLength={4000} required /></div>}
                  <div><label htmlFor="statusReason" className="detail-label">{needsReason ? 'Reason for reopening (required)' : 'Reason (optional)'}</label><input id="statusReason" value={statusReason} onChange={(event) => setStatusReason(event.target.value)} className="form-input" maxLength={500} required={needsReason} /></div>
                </div>
                <button type="button" onClick={submitStatus} disabled={!transition || (needsReason && !statusReason.trim()) || (needsResolution && !resolutionSummary.trim()) || updateStatus.isPending} className="primary-button">
                  {updateStatus.isPending ? 'Applying...' : 'Apply action'}
                </button>
              </>
            )}
            {updateStatus.isError && <p role="alert" className="workspace-error">{errorMessage(updateStatus.error, 'Unable to change workflow state.')}<ErrorReference error={updateStatus.error} /></p>}
          </div>}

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
        </aside>
      </div>
    </div>
  )
}
