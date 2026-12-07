import { apiClient } from './client'

export interface WorkItem {
  id: number
  publicReference: string | null
  subject: string
  status: string
  priority: string
  submittedAt: string
  updatedAt: string | null
  assignedAt: string | null
  nextDueAt: string | null
  assignedTo: string | null
}

export interface WorkspaceOverview {
  total: number
  open: number
  inProgress: number
  unassigned: number
  urgent: number
  completed: number
  resolved: number
  closed: number
  overdue: number
  awaitingReply: number
  newAssignments: number
  asOf: string
  focus: WorkItem[]
  recent: WorkItem[]
}

export interface QueueFilters {
  search: string
  from: string
  to: string
  status: string
  priority: string
  departmentId?: string
  categoryId?: string
  handlerId?: string
  focus: string
  sort: string
  page: number
}

export interface ResultPage<T> {
  items: T[]
  page: number
  hasMore: boolean
}

export interface WorkQueue extends ResultPage<WorkItem> {
  statuses: string[]
  asOf: string
}

export interface PersonalComplaint {
  id: number
  reference: string | null
  subject: string
  status: string
  submittedAt: string
  organization: string
  lastPublicReplyAt: string | null
}

export interface PersonalComplaints extends ResultPage<PersonalComplaint> {
  total: number
  resolved: number
  closed: number
  awaitingReply: number
  recentReplies: PersonalComplaint[]
}

export interface WorkspaceActivity {
  key: string
  kind: string
  occurredAt: string
  complaintId: number | null
  subject: string | null
}

export async function getWorkspaceActivity(organizationId: number, signal: AbortSignal) {
  const response = await apiClient.get<WorkspaceActivity[]>(`/organizations/${organizationId}/workspace/activity`, { signal })
  return response.data
}

export async function getWorkspace(organizationId: number, signal: AbortSignal) {
  const response = await apiClient.get<WorkspaceOverview>(`/organizations/${organizationId}/workspace`, { signal })
  return response.data
}

export async function getWorkQueue(organizationId: number, filters: QueueFilters, signal: AbortSignal) {
  const params = {
    ...filters,
    search: filters.search || undefined,
    from: filters.from || undefined,
    to: filters.to || undefined,
    status: filters.status || undefined,
    priority: filters.priority || undefined,
  }
  const response = await apiClient.get<WorkQueue>(`/organizations/${organizationId}/work-queue`, { params, signal })
  return response.data
}

export async function getMyComplaints(page: number, organizationId: number | undefined, signal: AbortSignal) {
  const response = await apiClient.get<PersonalComplaints>('/me/complaints', { params: { page, organizationId }, signal })
  return response.data
}
