import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router'
import { getLegalDocument, legalTitles, type LegalKind } from '../api/legal'
import { LegalLinks } from '../components/LegalLinks'
import { LegalText } from '../components/LegalText'
import { Button, ErrorReference, Message, Skeleton, usePageTitle } from '../components/ui'
import { formatWorkspaceDate } from '../components/workspaceDate'
import { PublicHomeLink } from './PublicEntryPages'

/** The public privacy and terms pages, for the platform or for one organization. */
export default function LegalPage({ kind }: { kind: LegalKind }) {
  const { slug } = useParams()
  usePageTitle(legalTitles[kind])
  const document = useQuery({ queryKey: ['legal', kind, slug ?? ''], queryFn: () => getLegalDocument(kind, slug) })

  return (
    <main className="min-h-screen bg-slate-50 px-4 py-10">
      <article className="page-enter legal-page">
        <PublicHomeLink />
        <h1>{legalTitles[kind]}</h1>
        {document.isPending && <Skeleton label="Loading the text…" rows={6} />}
        {document.isError && <>
          <Message tone="error">Unable to load this page.<ErrorReference error={document.error} /></Message>
          <Button variant="secondary" onClick={() => void document.refetch()}>Try again</Button>
        </>}
        {document.data && <>
          <p className="workspace-meta">
            {document.data.organizationName ? `${document.data.organizationName} · ` : ''}
            Version {document.data.version}
            {document.data.confirmedOn ? `, confirmed on ${formatWorkspaceDate(document.data.confirmedOn)}` : ''}
          </p>
          {document.data.isDraft && (
            <Message tone="warning">
              Draft. This is placeholder wording that has not been confirmed by the organization yet.
            </Message>
          )}
          <LegalText body={document.data.body} />
          <p className="legal-notice">{document.data.suspensionNotice}</p>
        </>}
        <LegalLinks slug={slug} />
      </article>
    </main>
  )
}
