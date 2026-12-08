import { apiClient } from './client'
import { withRetryKey } from './retry-key'

export interface PublicListItem {
  id: number
  name: string
  code: string
  description: string | null
}

export interface PublicListResponse {
  page: number
  pageSize: number
  totalCount: number
  items: PublicListItem[]
}

export interface PublicSubmissionOptions {
  name: string
  description: string | null
  website: string | null
  publicContactEmail: string | null
  allowRegisteredSubmissions: boolean
  allowGuestSubmissions: boolean
  allowAnonymousSubmissions: boolean
  anonymousRetentionDays: number
  termsVersion: string
}

export type SubmissionMode = 'registered' | 'guest' | 'anonymous'

export interface SubmitPublicComplaintRequest {
  subject: string
  description: string
  categoryId: number | null
  departmentId: number | null
  guestName?: string
  guestEmail?: string
  acceptedTerms: string
}

export interface PublicSubmissionResult {
  reference: string
  organization: string
  categoryId: number | null
  departmentId: number | null
  status: string
  submittedAt: string
  guestAccessToken: string | null
  guestAccessExpiresAt: string | null
}

export type PublicComplaintStatus = 'Submitted' | 'In progress' | 'Resolved' | 'Closed'

export interface PublicTimelineItem {
  kind: 'Submitted' | 'StatusChanged' | 'Reopened' | 'PublicReply' | 'ComplainantResponse'
  status: PublicComplaintStatus | null
  body: string | null
  occurredAt: string
}

export interface PublicComplaintTimeline {
  subject: string
  status: PublicComplaintStatus
  submittedAt: string
  nextCursor: string | null
  items: PublicTimelineItem[]
  /** True while the organization is suspended: updates can be read but nothing can be added. */
  readOnly?: boolean
}

export function publicComplaintHeaders(guestToken?: string) {
  return guestToken ? { 'X-Guest-Access-Token': guestToken, Authorization: false as const } : undefined
}

export interface PublicComplaintMessage {
  id: number
  messageType: 'PublicReply' | 'ComplainantResponse'
  body: string
  createdAt: string
  author: string | null
}

// The form needs every choice, so follow the pages until the list is complete.
async function getWholePublicList(path: string): Promise<PublicListResponse> {
  const pageSize = 100
  const items: PublicListItem[] = []
  for (let page = 1; ; page++) {
    const { data } = await apiClient.get<PublicListResponse>(path, { params: { page, pageSize } })
    items.push(...data.items)
    // A short page is the last one, whatever the reported total says.
    if (data.items.length < pageSize)
      return { page: 1, pageSize: items.length, totalCount: items.length, items }
  }
}

export function getPublicCategories(slug: string): Promise<PublicListResponse> {
  return getWholePublicList(`/public/organizations/${encodeURIComponent(slug)}/categories`)
}

export function getPublicDepartments(slug: string): Promise<PublicListResponse> {
  return getWholePublicList(`/public/organizations/${encodeURIComponent(slug)}/departments`)
}

export async function getPublicSubmissionOptions(slug: string): Promise<PublicSubmissionOptions> {
  const response = await apiClient.get<PublicSubmissionOptions>(
    `/public/organizations/${encodeURIComponent(slug)}/submission-options`,
  )
  return response.data
}

export async function submitPublicComplaint(
  slug: string,
  request: SubmitPublicComplaintRequest,
  mode: SubmissionMode,
): Promise<PublicSubmissionResult> {
  const response = await withRetryKey(['complaint', slug, mode, request], (retry) => apiClient.post<PublicSubmissionResult>(
    `/public/organizations/${encodeURIComponent(slug)}/complaints`,
    { ...request, submissionMode: mode },
    { headers: mode === 'registered' ? retry : { ...retry, Authorization: false } },
  ))
  return response.data
}

export async function getPublicTimeline(
  reference: string, guestToken?: string, before?: string, signal?: AbortSignal,
): Promise<PublicComplaintTimeline> {
  const response = await apiClient.get<PublicComplaintTimeline>(
    `/public/complaints/${encodeURIComponent(reference)}/timeline`,
    { headers: publicComplaintHeaders(guestToken), params: before ? { before } : undefined, signal },
  )
  return response.data
}

export async function sendPublicMessage(
  reference: string,
  body: string,
  guestAccessToken?: string,
): Promise<PublicComplaintMessage> {
  const response = await withRetryKey(['public-message', reference, body], (retry) => apiClient.post<PublicComplaintMessage>(
    `/public/complaints/${encodeURIComponent(reference)}/messages`,
    { body, messageType: 'ComplainantResponse' },
    { headers: { ...publicComplaintHeaders(guestAccessToken), ...retry } },
  ))
  return response.data
}

export async function revokeComplaintCredential(reference: string, credential: string): Promise<void> {
  await apiClient.post(`/public/complaints/${encodeURIComponent(reference)}/guest/revoke`, undefined,
    { headers: publicComplaintHeaders(credential) })
}
