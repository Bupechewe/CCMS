import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { getLegalSettings, legalTitles, publishLegalText, type LegalDocument, type LegalKind } from '../api/legal'
import { apiError, refusalMessage } from '../api/api-error'
import { Button, EmptyState, ErrorReference, Message, Skeleton, useConfirm, usePageTitle, useToast } from '../components/ui'
import { DashboardHeader, WorkspacePanel } from '../components/WorkspacePanels'
import { formatWorkspaceDate } from '../components/workspaceDate'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'

const minimumLength = 50
const maximumLength = 40000

export default function OrganizationLegalPage() {
  usePageTitle('Legal text')
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id
  const settings = useQuery({
    queryKey: ['legal-settings', organizationId],
    queryFn: () => getLegalSettings(organizationId!),
    enabled: organizationId !== undefined,
  })

  return (
    <div className="workspace">
      <DashboardHeader title="Legal text"
        description="The privacy notice and terms people see for your organization. Until you publish your own, the platform's draft applies." />
      {settings.isPending && <Skeleton label="Loading your legal text…" rows={5} />}
      {settings.isError && <>
        <Message tone="error">Unable to load your legal text.<ErrorReference error={settings.error} /></Message>
        <Button variant="secondary" onClick={() => void settings.refetch()}>Try again</Button>
      </>}
      {settings.data && activeOrganization && <>
        {(['terms', 'privacy'] as const).map((kind) => (
          <Editor key={`${kind}:${settings.data[kind].versionKey}`} organizationId={activeOrganization.id} kind={kind}
            current={settings.data[kind]} slug={activeOrganization.slug} onPublished={() => settings.refetch()} />
        ))}
        <WorkspacePanel title="Earlier publications">
          {settings.data.history.length === 0
            ? <EmptyState title="Nothing published yet">Your organization uses the platform's draft wording.</EmptyState>
            : <ul className="blocker-list">
              {settings.data.history.map((item) => (
                <li key={`${item.kind}:${item.version}`}>
                  <p>{legalTitles[item.kind]}, version {item.version}</p>
                  <p className="workspace-meta">Confirmed on {formatWorkspaceDate(item.confirmedOn, true)} by {item.confirmedBy}</p>
                </li>
              ))}
            </ul>}
        </WorkspacePanel>
      </>}
    </div>
  )
}

function Editor({ organizationId, kind, current, slug, onPublished }: {
  organizationId: number
  kind: LegalKind
  current: LegalDocument
  slug: string
  onPublished: () => Promise<unknown>
}) {
  const own = current.versionKey.startsWith('org:')
  const [body, setBody] = useState(current.body)
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ message: string; error: unknown }>()
  const confirm = useConfirm()
  const toast = useToast()
  const title = legalTitles[kind]
  const named = kind === 'terms' ? 'these terms of use' : 'this privacy notice'
  const length = body.trim().length
  const id = `legal-${kind}`

  async function publish() {
    if (!await confirm({
      title: `Publish ${named}?`,
      message: kind === 'terms'
        ? 'It replaces the current text. People are asked to accept it at their next sign-in.'
        : 'It replaces the current text straight away.',
      confirmLabel: 'Publish',
    })) return
    setBusy(true)
    setFailure(undefined)
    try {
      await publishLegalText(organizationId, kind, body.trim(), own ? current.version : 0)
      toast.success(`${title} published.`)
      await onPublished()
    } catch (error) {
      setFailure({
        message: apiError(error)?.code === 'legal_text_changed'
          ? 'Someone else published a newer text. Reload the page and check it before publishing.'
          : refusalMessage(error, 'Unable to publish the text.'),
        error,
      })
    } finally {
      setBusy(false)
    }
  }

  return (
    <WorkspacePanel title={title}>
      <p className="workspace-meta">
        {own && current.confirmedOn
          ? `Your wording, version ${current.version}, confirmed on ${formatWorkspaceDate(current.confirmedOn)}.`
          : "The platform's draft wording is shown to your users."}{' '}
        <a className="workspace-link" href={`/public/organizations/${encodeURIComponent(slug)}/${kind}`}
          target="_blank" rel="noopener noreferrer">View the public page</a>
      </p>
      <p className="workspace-meta">Always shown below your text: {current.suspensionNotice}</p>
      <form className="grid gap-3" onSubmit={(event) => { event.preventDefault(); void publish() }}>
        <label htmlFor={id}>{title} text</label>
        <textarea id={id} className="form-input min-h-56" maxLength={maximumLength} value={body}
          aria-describedby={`${id}-hint`} onChange={(event) => { setBody(event.target.value); setConfirmed(false) }} />
        <p id={`${id}-hint`} className="workspace-meta">
          Plain text. Start a heading line with ## and leave a blank line between paragraphs. {length} of {maximumLength}{' '}
          characters, at least {minimumLength}.
        </p>
        <label className="terms-check">
          <input type="checkbox" checked={confirmed} onChange={(event) => setConfirmed(event.target.checked)} />
          <span>I confirm our organization has agreed {named}.</span>
        </label>
        {failure && <Message tone="error">{failure.message}<ErrorReference error={failure.error} /></Message>}
        <Button type="submit" busy={busy} busyLabel="Publishing..." disabled={!confirmed || length < minimumLength}>
          Publish {title.toLowerCase()}
        </Button>
      </form>
    </WorkspacePanel>
  )
}
