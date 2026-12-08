import { useState } from 'react'
import { useLocation } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import type { OrganizationMembership } from '../../api/auth'
import type { ReactNode } from 'react'
import { useOrganizations } from '../../hooks/useOrganizations'
import { OrganizationContext } from './organization-context'
import { acceptsOrganizationParameter } from './organization-parameter'

const olderTenantKeys = new Set([
  'complaints', 'complaint', 'complaint-messages', 'complaint-lifecycle',
  'complaint-priority-history', 'organization-members',
])

export function OrganizationProvider({ children }: { children: ReactNode }) {
  const { pathname, search } = useLocation()
  const [selectedId, setSelectedId] = useState<number | null>(() => {
    if (!acceptsOrganizationParameter(pathname)) return null
    const requested = Number(new URLSearchParams(search).get('organization'))
    return Number.isSafeInteger(requested) && requested > 0 ? requested : null
  })
  const [isSwitching, setIsSwitching] = useState(false)
  const { data: organizations = [], isPending, isError, refetch } = useOrganizations()
  const queryClient = useQueryClient()

  const activeOrganization =
    organizations.find((organization) => organization.id === selectedId) ??
    (organizations.length === 1 ? organizations[0] : null) ??
    null

  async function selectOrganization(organizationId: number) {
    if (isSwitching || organizationId === activeOrganization?.id) return false
    setIsSwitching(true)
    try {
      const updated = await refetch()
      if (!updated.isSuccess || !updated.data.some((org) => org.id === organizationId)) return false

      const tenantQueries = {
        predicate: ({ queryKey }: { queryKey: readonly unknown[] }) =>
          queryKey[0] === 'organization' || olderTenantKeys.has(String(queryKey[0])),
      }
      await queryClient.cancelQueries(tenantQueries)
      queryClient.removeQueries(tenantQueries)
      setSelectedId(organizationId)
      return true
    } finally {
      setIsSwitching(false)
    }
  }

  function updateOrganizationName(organizationId: number, name: string) {
    setSelectedId((current) => current ?? activeOrganization?.id ?? null)
    queryClient.setQueryData<OrganizationMembership[]>(['organizations'], (current) => current?.map((item) =>
      item.id === organizationId ? { ...item, name } : item,
    ).sort((left, right) => left.name.localeCompare(right.name)))
    void queryClient.invalidateQueries({ queryKey: ['organizations'], exact: true }, { cancelRefetch: false })
  }

  async function enterNewOrganization(organization: OrganizationMembership) {
    await queryClient.cancelQueries({ queryKey: ['organizations'] })
    queryClient.setQueryData<OrganizationMembership[]>(['organizations'], (current = []) =>
      [...current.filter((item) => item.id !== organization.id), organization]
        .sort((left, right) => left.name.localeCompare(right.name)),
    )
    setSelectedId(organization.id)
  }

  return (
    <OrganizationContext.Provider value={{
      activeOrganization, organizations, isLoading: isPending, hasError: isError, retry: refetch, isSwitching, selectOrganization, enterNewOrganization, updateOrganizationName,
    }}>
      {children}
    </OrganizationContext.Provider>
  )
}
