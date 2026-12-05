import { apiClient } from './client'

export interface SubmissionSettings {
  allowRegisteredSubmissions: boolean
  allowGuestSubmissions: boolean
  allowAnonymousSubmissions?: boolean
  anonymousRetentionDays?: number
}

export interface OrganizationMember {
  membershipId: number
  userId: number
  fullName: string
  email: string
  role: string
  isActive: boolean
  joinedAt: string
}

export interface OrganizationInvitation {
  id: number
  email: string
  role: string
  createdAt: string
  expiresAt: string
  acceptedAt: string | null
  status: 'Pending' | 'Accepted' | 'Revoked' | 'Expired'
}

export async function getSubmissionSettings(organizationId: number) {
  const response = await apiClient.get<SubmissionSettings>(
    `/organizations/${organizationId}/complaint-submission-settings`,
  )
  return response.data
}

export async function updateSubmissionSettings(
  organizationId: number,
  settings: SubmissionSettings,
) {
  const response = await apiClient.put<SubmissionSettings>(
    `/organizations/${organizationId}/complaint-submission-settings`,
    settings,
  )
  return response.data
}

export async function getOrganizationMembers(organizationId: number) {
  const response = await apiClient.get<OrganizationMember[]>(
    `/organizations/${organizationId}/members`,
  )
  return response.data
}

export async function changeMemberRole(
  organizationId: number,
  membershipId: number,
  role: string,
) {
  const response = await apiClient.patch(
    `/organizations/${organizationId}/members/${membershipId}/role`,
    { role },
  )
  return response.data
}

export async function deactivateMember(organizationId: number, membershipId: number) {
  await apiClient.delete(`/organizations/${organizationId}/members/${membershipId}`)
}

export async function reactivateMember(organizationId: number, membershipId: number) {
  await apiClient.post(`/organizations/${organizationId}/members/${membershipId}/reactivate`)
}

export async function transferOwnership(organizationId: number, targetMembershipId: number) {
  const response = await apiClient.post(
    `/organizations/${organizationId}/ownership/transfer`,
    { targetMembershipId },
  )
  return response.data
}

export async function getInvitations(organizationId: number) {
  const response = await apiClient.get<OrganizationInvitation[]>(
    `/organizations/${organizationId}/invitations`, { params: { includeHistory: true } },
  )
  return response.data
}

export async function createInvitation(
  organizationId: number,
  email: string,
  role: 'OrganizationAdministrator' | 'ComplaintHandler' | 'Complainant',
) {
  const response = await apiClient.post(
    `/organizations/${organizationId}/invitations`,
    { email, role },
  )
  return response.data
}

export async function revokeInvitation(organizationId: number, invitationId: number) {
  await apiClient.delete(`/organizations/${organizationId}/invitations/${invitationId}`)
}

export async function acceptInvitation(token: string) {
  const response = await apiClient.post<{ message: string; organizationId: number; role: string }>(
    '/organizations/invitations/accept',
    { token },
  )
  return response.data
}

export async function getMembershipHistory(organizationId: number, page: number) {
  const response = await apiClient.get<{
    totalCount: number
    pageSize: number
    items: { id: number; eventType: string; targetUserId: number | null; targetEmail: string | null; occurredAt: string }[]
  }>(`/organizations/${organizationId}/audit-events`, { params: { membershipOnly: true, page, pageSize: 10 } })
  return response.data
}

export async function previewInvitation(token: string, signal: AbortSignal) {
  return (await apiClient.post<{
    organization: string
    role: string
    expiresAt: string
    matchesAccount: boolean | null
  }>('/public/invitations/preview', { token }, { signal })).data
}
