import { apiClient } from './client'

export type LegalKind = 'privacy' | 'terms'

export const legalTitles: Record<LegalKind, string> = { privacy: 'Privacy notice', terms: 'Terms of use' }

export interface LegalDocument {
  kind: LegalKind
  versionKey: string
  version: number
  body: string
  isDraft: boolean
  confirmedOn: string | null
  organizationName: string | null
  suspensionNotice: string
}

export interface LegalSettings {
  privacy: LegalDocument
  terms: LegalDocument
  history: Array<{ kind: LegalKind; version: number; confirmedOn: string; confirmedBy: string }>
}

/** The platform's text, or the organization's own where it has published one. */
export async function getLegalDocument(kind: LegalKind, slug?: string): Promise<LegalDocument> {
  const base = slug ? `/public/organizations/${encodeURIComponent(slug)}` : '/public'
  return (await apiClient.get<LegalDocument>(`${base}/legal/${kind}`)).data
}

export async function getLegalSettings(organizationId: number): Promise<LegalSettings> {
  return (await apiClient.get<LegalSettings>(`/organizations/${organizationId}/legal`)).data
}

export async function publishLegalText(organizationId: number, kind: LegalKind, body: string, basedOnVersion: number) {
  await apiClient.post(`/organizations/${organizationId}/legal/${kind}`, { body, confirmed: true, basedOnVersion })
}

export async function getPendingTerms(): Promise<LegalDocument[]> {
  return (await apiClient.get<LegalDocument[]>('/me/terms')).data
}

export async function acceptTerms(versionKeys: string[]): Promise<void> {
  await apiClient.post('/me/terms/accept', { versionKeys })
}
