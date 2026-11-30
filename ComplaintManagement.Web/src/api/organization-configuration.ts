import { apiClient } from './client'

export interface ConfigurationItem {
  id: number
  name: string
  code: string
  description: string | null
  isActive: boolean
  createdAt: string
}

export interface ItemRequest {
  name: string
  code: string
  description: string | null
  isActive: boolean
}

export interface SlaPolicy {
  id: number
  organizationId: number
  isActive: boolean
  responseTargetMinutes: number
  resolutionTargetMinutes: number
  timeBasis: string
  createdAt: string
  updatedAt: string | null
}

export async function getDepartments(organizationId: number): Promise<ConfigurationItem[]> {
  const response = await apiClient.get<ConfigurationItem[]>(`/organizations/${organizationId}/departments`)
  return response.data
}

export async function createDepartment(organizationId: number, request: ItemRequest): Promise<ConfigurationItem> {
  const response = await apiClient.post<ConfigurationItem>(`/organizations/${organizationId}/departments`, request)
  return response.data
}

export async function updateDepartment(organizationId: number, departmentId: number, request: ItemRequest): Promise<ConfigurationItem> {
  const response = await apiClient.put<ConfigurationItem>(`/organizations/${organizationId}/departments/${departmentId}`, request)
  return response.data
}

export async function getCategories(organizationId: number): Promise<ConfigurationItem[]> {
  const response = await apiClient.get<ConfigurationItem[]>(`/organizations/${organizationId}/categories`)
  return response.data
}

export async function createCategory(organizationId: number, request: ItemRequest): Promise<ConfigurationItem> {
  const response = await apiClient.post<ConfigurationItem>(`/organizations/${organizationId}/categories`, request)
  return response.data
}

export async function updateCategory(organizationId: number, categoryId: number, request: ItemRequest): Promise<ConfigurationItem> {
  const response = await apiClient.put<ConfigurationItem>(`/organizations/${organizationId}/categories/${categoryId}`, request)
  return response.data
}

export async function getSlaPolicy(organizationId: number): Promise<SlaPolicy> {
  const response = await apiClient.get<SlaPolicy>(`/organizations/${organizationId}/sla-policy`)
  return response.data
}

export async function updateSlaPolicy(
  organizationId: number,
  responseTargetMinutes: number,
  resolutionTargetMinutes: number,
  isActive: boolean,
): Promise<SlaPolicy> {
  const response = await apiClient.put<SlaPolicy>(`/organizations/${organizationId}/sla-policy`, {
    responseTargetMinutes,
    resolutionTargetMinutes,
    isActive,
  })
  return response.data
}
