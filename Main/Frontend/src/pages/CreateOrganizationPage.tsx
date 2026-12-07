import { useEffect, useState, type FormEvent } from 'react'
import axios from 'axios'
import { Link, useNavigate } from 'react-router'
import { useAuth } from '../stores/auth/useAuth'
import { createOrganization } from '../api/auth'
import { DashboardHeader, WorkspacePanel } from '../components/WorkspacePanels'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

export default function CreateOrganizationPage() {
  const { enterNewOrganization, organizations, selectOrganization, activeOrganization } = useActiveOrganization()
  const { user } = useAuth()
  const draftKey = `ccms.organization-draft.${user?.id}`
  const [draft] = useState<Partial<{ name: string; slug: string; description: string; website: string; email: string }>>(() => {
    try { return JSON.parse(sessionStorage.getItem(draftKey) ?? '{}') }
    catch { return {} }
  })
  const navigate = useNavigate()
  const [name, setName] = useState(draft.name ?? '')
  const [customSlug, setCustomSlug] = useState(draft.slug)
  const [description, setDescription] = useState(draft.description ?? '')
  const [website, setWebsite] = useState(draft.website ?? '')
  const [email, setEmail] = useState(draft.email ?? '')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string>()
  const slug = customSlug ?? name.normalize('NFKD').replace(/\p{Mark}/gu, '').toLowerCase()
    .replace(/[^a-z0-9]+/g, '-').slice(0, 100).replace(/^-|-$/g, '')

  const existing = organizations.find((item) => item.slug === slug && item.role === 'Owner')
  useEffect(() => {
    try { sessionStorage.setItem(draftKey, JSON.stringify({ name, slug: customSlug, description, website, email })) }
    catch { /* The form can still be submitted. */ }
  }, [draftKey, name, customSlug, description, website, email])

  async function resume(id: number) {
    if (activeOrganization?.id === id || await selectOrganization(id))
      void navigate(`/settings/setup?organization=${id}`)
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending) return
    setError(undefined)
    setPending(true)
    try {
      const organization = await createOrganization(name.trim(), slug.trim().toLowerCase(), {
        description: description.trim() || undefined, website: website.trim() || undefined,
        publicContactEmail: email.trim() || undefined,
      })
      try { sessionStorage.removeItem(draftKey) } catch { /* Storage is optional. */ }
      await enterNewOrganization(organization)
      void navigate(`/settings/setup?organization=${organization.id}`, { replace: true })
    } catch (caught) {
      const message = axios.isAxiosError<{ message?: string }>(caught) ? caught.response?.data?.message : undefined
      setError(message ?? 'Unable to create the organization. Check the information and try again.')
      setPending(false)
    }
  }

  return (
    <div className="workspace">
      <DashboardHeader title="Create an organization" description="Set up a complaint portal for your organization. You’ll become its owner." />
      <WorkspacePanel title="Organization details">
        <form className="setup-form" onSubmit={(event) => void submit(event)}>
          <label htmlFor="organization-name">Organization name</label>
          <input id="organization-name" className="form-input" required minLength={2} maxLength={200}
            value={name} onChange={(event) => setName(event.target.value)} autoComplete="organization" disabled={pending} />
          <label htmlFor="organization-slug">Public portal address</label>
          <input id="organization-slug" className="form-input" required minLength={2} maxLength={100}
            pattern="[a-z0-9]+(?:-[a-z0-9]+)*" aria-describedby="organization-slug-hint" disabled={pending}
            value={slug} onChange={(event) => setCustomSlug(event.target.value)} autoCapitalize="none" spellCheck={false} />
          <p id="organization-slug-hint" className="workspace-meta">Use lowercase letters, numbers, and single hyphens. Your portal address will end in /public/organizations/{slug || 'your-organization'}.</p>
          <label htmlFor="creation-description">Public description (optional)</label>
          <textarea id="creation-description" className="form-input" maxLength={1000} value={description}
            onChange={(event) => setDescription(event.target.value)} disabled={pending} />
          <label htmlFor="creation-website">Website (optional)</label>
          <input id="creation-website" type="url" className="form-input" maxLength={500} value={website}
            onChange={(event) => setWebsite(event.target.value)} disabled={pending} />
          <label htmlFor="creation-email">Public contact email (optional)</label>
          <input id="creation-email" type="email" className="form-input" maxLength={320} value={email}
            onChange={(event) => setEmail(event.target.value)} disabled={pending} />
          {existing && <Link to={`/settings/setup?organization=${existing.id}`} onClick={(event) => { event.preventDefault(); void resume(existing.id) }} className="workspace-link">Resume setup for {existing.name}</Link>}
          {error && <p className="workspace-error" role="alert">{error}</p>}
          <button className="primary-button" type="submit" disabled={pending}>{pending ? 'Creating…' : 'Create organization'}</button>
        </form>
      </WorkspacePanel>
    </div>
  )
}
