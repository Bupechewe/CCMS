import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { getOrganizationProfile, organizationSaveError, saveOrganizationProfile, type OrganizationProfile } from '../api/organization-profile'
import type { OrganizationMembership } from '../api/auth'
import { DashboardHeader, WorkspaceError, WorkspacePanel } from '../components/WorkspacePanels'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export default function OrganizationProfilePage() {
  const { activeOrganization } = useActiveOrganization()
  return activeOrganization && <OrganizationProfileEditor key={activeOrganization.id} organization={activeOrganization} />
}

function OrganizationProfileEditor({ organization }: { organization: OrganizationMembership }) {
  const queryClient = useQueryClient()
  const { updateOrganizationName } = useActiveOrganization()
  const profileKey = ['organization', organization.id, 'profile'] as const
  const profile = useQuery({
    queryKey: profileKey,
    queryFn: ({ signal }) => getOrganizationProfile(organization.id, signal),
    retry: false,
  })
  const [draft, setDraft] = useState<Omit<OrganizationProfile, 'slug'> | null>(null)
  const values = draft ?? profile.data
  const save = useMutation({
    mutationFn: (changes: Omit<OrganizationProfile, 'slug'>) => saveOrganizationProfile(organization.id, {
      name: changes.name, description: changes.description, website: changes.website, publicContactEmail: changes.publicContactEmail,
    }),
    onSuccess: async (saved) => {
      await queryClient.cancelQueries({ queryKey: profileKey, exact: true })
      queryClient.setQueryData(profileKey, saved)
      updateOrganizationName(organization.id, saved.name)
      setDraft(null)
    },
  })

  function change(field: keyof Omit<OrganizationProfile, 'slug'>, value: string) {
    if (!values) return
    setDraft({ ...values, [field]: value })
    save.reset()
  }

  return (
    <div className="workspace">
      <DashboardHeader title="Organization profile" context={organization.name}
        description="Manage the name and contact information shown on your public complaint portal.">
        <Link to="/settings/setup" className="workspace-header-secondary">Organization setup</Link>
      </DashboardHeader>
      <WorkspacePanel title="Public identity">
        {profile.isError ? <WorkspaceError message="Unable to load the organization profile." onRetry={() => void profile.refetch()} error={profile.error} />
          : !values ? <p role="status" className="workspace-empty">Loading organization profile…</p>
            : <form onSubmit={(event) => {
                event.preventDefault()
                if (draft && !save.isPending) save.mutate(draft)
              }}>
                <fieldset disabled={save.isPending} className="grid gap-4 sm:grid-cols-2">
                  <div className="workspace-field">
                    <label htmlFor="profile-name">Organization name</label>
                    <input id="profile-name" className="form-input" required minLength={2} maxLength={200} value={values.name} onChange={(event) => change('name', event.target.value)} />
                  </div>
                  <div>
                    <p className="text-sm font-semibold">Public portal address</p>
                    <p className="workspace-meta mt-2 break-all">/public/organizations/{profile.data?.slug}</p>
                  </div>
                  <div className="workspace-field sm:col-span-2">
                    <label htmlFor="profile-description">Public description</label>
                    <textarea id="profile-description" className="form-input" rows={4} maxLength={1000} value={values.description ?? ''} onChange={(event) => change('description', event.target.value)} />
                  </div>
                  <div className="workspace-field">
                    <label htmlFor="profile-website">Website</label>
                    <input id="profile-website" className="form-input" type="url" maxLength={500} value={values.website ?? ''} onChange={(event) => change('website', event.target.value)} />
                  </div>
                  <div className="workspace-field">
                    <label htmlFor="profile-contact">Public contact email</label>
                    <input id="profile-contact" className="form-input" type="email" maxLength={320} value={values.publicContactEmail ?? ''} onChange={(event) => change('publicContactEmail', event.target.value)} />
                  </div>
                </fieldset>
                {save.isError && <p role="alert" className="workspace-error mt-3">{organizationSaveError(save.error, 'Unable to save the organization profile.')}</p>}
                {save.isSuccess && <p role="status" className="mt-3 text-sm text-emerald-800">Organization profile saved.</p>}
                <button className="workspace-primary mt-4" type="submit" disabled={!draft || save.isPending}>
                  {save.isPending ? 'Saving…' : 'Save profile'}
                </button>
              </form>}
      </WorkspacePanel>
    </div>
  )
}
