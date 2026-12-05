import { apiClient } from './client'
import { publicComplaintHeaders } from './public-complaints'

export interface ComplaintAttachment {
  id: number
  originalFileName: string
  contentType: string
  sizeBytes: number
  visibility?: 'Public' | 'Internal'
}

export type AttachmentScope =
  | { kind: 'staff'; organizationId: number; complaintId: number }
  | { kind: 'public'; reference: string; guestToken?: string }

function attachmentUrl(scope: AttachmentScope) {
  return scope.kind === 'staff'
    ? `/organizations/${scope.organizationId}/complaints/${scope.complaintId}/attachments`
    : `/public/complaints/${encodeURIComponent(scope.reference)}/attachments`
}

function headersFor(scope: AttachmentScope) {
  return scope.kind === 'public' ? publicComplaintHeaders(scope.guestToken) : undefined
}

export async function getComplaintAttachments(scope: AttachmentScope, signal: AbortSignal) {
  const response = await apiClient.get<ComplaintAttachment[]>(attachmentUrl(scope), {
    headers: headersFor(scope), signal,
  })
  return response.data
}

export async function uploadComplaintAttachment(
  scope: AttachmentScope,
  file: File,
  visibility: 'Public' | 'Internal',
  onProgress: (percent: number | null) => void,
) {
  const form = new FormData()
  form.append('file', file)
  const response = await apiClient.post<ComplaintAttachment>(attachmentUrl(scope), form, {
    params: scope.kind === 'staff' ? { visibility } : undefined,
    headers: { ...headersFor(scope), 'Content-Type': 'multipart/form-data' },
    onUploadProgress: ({ loaded, total }) =>
      onProgress(total ? Math.min(100, Math.round(loaded / total * 100)) : null),
  })
  return response.data
}

export async function downloadComplaintAttachment(scope: AttachmentScope, attachmentId: number) {
  const suffix = scope.kind === 'staff' ? '/download' : ''
  const response = await apiClient.get<Blob>(`${attachmentUrl(scope)}/${attachmentId}${suffix}`, {
    responseType: 'blob', headers: headersFor(scope),
  })
  return response.data
}

export async function deleteComplaintAttachment(
  scope: Extract<AttachmentScope, { kind: 'staff' }>,
  attachmentId: number,
) {
  await apiClient.delete(`${attachmentUrl(scope)}/${attachmentId}`)
}
