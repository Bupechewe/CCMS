import { apiClient } from './client'

export interface DeletionBlocker {
  code: string
  message: string
  organizationName: string | null
  complaintReferences: string[]
}

export interface DeletionStatus {
  graceDays: number
  blockers: DeletionBlocker[]
}

export async function getDeletionStatus(): Promise<DeletionStatus> {
  return (await apiClient.get<DeletionStatus>('/me/deletion')).data
}

export async function requestAccountDeletion(currentPassword: string): Promise<{ message: string; cancelBy: string }> {
  return (await apiClient.post<{ message: string; cancelBy: string }>('/me/deletion', { currentPassword })).data
}

export async function cancelAccountDeletion(email: string, password: string): Promise<void> {
  await apiClient.post('/auth/cancel-deletion', { email, password })
}
