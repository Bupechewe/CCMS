import { createContext } from 'react'
import type { OrganizationMembership } from '../../api/auth'

export interface OrganizationState {
  activeOrganization: OrganizationMembership | null
  organizations: OrganizationMembership[]
  isLoading: boolean
  hasError?: boolean
  retry?: () => Promise<unknown>
  isSwitching: boolean
  enterNewOrganization: (organization: OrganizationMembership) => Promise<void>
  updateOrganizationName: (organizationId: number, name: string) => void
  selectOrganization: (organizationId: number) => Promise<boolean>
}

export const OrganizationContext =
  createContext<OrganizationState | undefined>(undefined)
