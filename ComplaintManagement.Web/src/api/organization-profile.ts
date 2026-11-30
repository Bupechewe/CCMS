import axios from 'axios'
import { apiClient } from './client'

export interface OrganizationProfile {
  name: string
  slug: string
  description: string | null
  website: string | null
  publicContactEmail: string | null
}

export type PriorityLevel = 'Low' | 'Normal' | 'High' | 'Urgent'

export interface PriorityOption {
  priority: PriorityLevel
  label: string
  description: string | null
  displayOrder: number
  isActive: boolean
}

export async function getOrganizationProfile(organizationId: number, signal: AbortSignal) {
  const response = await apiClient.get<OrganizationProfile>(`/organizations/${organizationId}/profile`, { signal })
  return response.data
}

export async function saveOrganizationProfile(organizationId: number, profile: Omit<OrganizationProfile, 'slug'>) {
  const response = await apiClient.put<OrganizationProfile>(`/organizations/${organizationId}/profile`, profile)
  return response.data
}

export async function getPriorityOptions(organizationId: number, signal: AbortSignal) {
  const response = await apiClient.get<PriorityOption[]>(`/organizations/${organizationId}/priority-options`, { signal })
  return response.data
}

export async function savePriorityOptions(organizationId: number, options: PriorityOption[]) {
  const response = await apiClient.put<PriorityOption[]>(`/organizations/${organizationId}/priority-options`, options)
  return response.data
}

export function priorityLabel(options: PriorityOption[] | undefined, priority: string) {
  return options?.find((option) => option.priority === priority)?.label ?? priority
}

export function organizationSaveError(error: unknown, fallback: string) {
  if (axios.isAxiosError<{ message?: string }>(error)) {
    if (error.response?.status === 403) return 'You do not have permission to edit these settings.'
    if (error.response?.status === 400 && error.response.data?.message) return error.response.data.message
  }
  return fallback
}
