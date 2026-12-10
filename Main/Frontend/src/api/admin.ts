import { apiClient } from './client'

// What platform administrators can see and do. Nothing here carries complaint content.

export interface AdminPage<T> { items: T[]; page: number; pageSize: number; total: number }

export interface AdminAccount {
  id: number
  fullName: string
  email: string | null
  status: 'Active' | 'Suspended' | 'Deactivated' | 'Unverified' | 'Deletion pending' | 'Deleted'
  emailConfirmed: boolean
  isPlatformAccount: boolean
  isPlatformAdmin: boolean
  lockedUntil: string | null
  createdAt: string
  suspendedAt: string | null
}

export interface AdminAccountDetail {
  account: AdminAccount
  organizations: Array<{ id: number; name: string; role: string }>
}

export interface AdminOrganization {
  id: number
  name: string
  slug: string
  status: 'Active' | 'Suspended' | 'Deactivated'
  memberCount: number
  createdAt: string
  suspendedAt: string | null
}

export interface AdminOrganizationDetail {
  organization: AdminOrganization
  owners: Array<{ id: number; fullName: string; email: string | null }>
}

export interface RestorePreview { anonymousComplaints: number; attachmentFiles: number }

export interface AdminPerson { id: number; fullName: string; email: string | null }

export interface AdminAuditEntry {
  id: number
  eventType: string
  occurredAt: string
  actor: AdminPerson | null
  account: AdminPerson | null
  organizationId: number | null
  organizationName: string | null
  reason: string | null
  details: string | null
  ipAddress: string | null
}

export interface AdminHealth {
  checks: Array<{ name: string; status: string }>
  email: { deliveryEnabled: boolean; pending: number; failed: number; oldestPendingAt: string | null }
  jobs: Array<{ name: string; enabled: boolean; lastRunAt: string | null; lastRunSucceeded: boolean | null }>
}

export interface AdminOverview {
  totalAccounts: number
  activeAccounts: number
  suspendedAccounts: number
  totalOrganizations: number
  suspendedOrganizations: number
  platformAdministrators: number
}

const get = async <T>(url: string, params?: object) => (await apiClient.get<T>(url, { params })).data

export const getAccounts = (search: string, page: number) =>
  get<AdminPage<AdminAccount>>('/admin/accounts', { search: search || undefined, page })
export const getAccount = (id: number) => get<AdminAccountDetail>(`/admin/accounts/${id}`)
export const getOrganizationsPage = (search: string, page: number) =>
  get<AdminPage<AdminOrganization>>('/admin/organizations', { search: search || undefined, page })
export const getOrganization = (id: number) => get<AdminOrganizationDetail>(`/admin/organizations/${id}`)
export const getRestorePreview = (id: number) => get<RestorePreview>(`/admin/organizations/${id}/restore-preview`)
export const getPlatformAdmins = () => get<AdminAccount[]>('/admin/admins')
export const getOverview = () => get<AdminOverview>('/admin/overview')
export const getAuditTrail = (filter: { userId?: number; organizationId?: number; page: number; pageSize?: number }) =>
  get<AdminPage<AdminAuditEntry>>('/admin/audit', filter)
export const getPlatformHealth = () => get<AdminHealth>('/admin/health')

export async function actOnAccount(id: number, action: 'suspend' | 'restore' | 'unlock' | 'password-reset', reason: string) {
  await apiClient.post(`/admin/accounts/${id}/${action}`, { reason })
}

export async function actOnOrganization(id: number, action: 'suspend' | 'restore', reason: string) {
  await apiClient.post(`/admin/organizations/${id}/${action}`, { reason })
}

export async function addPlatformAdmin(fullName: string, email: string, reason: string) {
  return (await apiClient.post<{ id: number; codeSent: boolean }>('/admin/admins', { fullName, email, reason })).data
}

export async function removePlatformAdmin(id: number, reason: string) {
  await apiClient.post(`/admin/admins/${id}/remove`, { reason })
}
