import { useContext } from 'react'
import { OrganizationContext } from './organization-context'

export function useActiveOrganization() {
  const context = useContext(OrganizationContext)

  if (!context) {
    throw new Error(
      'useActiveOrganization must be used within OrganizationProvider',
    )
  }

  return context
}
