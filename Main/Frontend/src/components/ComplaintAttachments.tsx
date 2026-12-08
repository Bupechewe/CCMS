import { useEffect, useId, useMemo, useRef, useState } from 'react'
import axios from 'axios'
import { Download, Trash2, Upload } from 'lucide-react'
import {
  deleteComplaintAttachment, downloadComplaintAttachment, getComplaintAttachments,
  uploadComplaintAttachment, type AttachmentScope, type ComplaintAttachment,
} from '../api/complaint-attachments'
import { WorkspaceError, WorkspacePanel } from './WorkspacePanels'
import { EmptyState, Skeleton, useConfirm } from './ui'
import { ErrorReference } from './ui/ErrorReference'

const fileLimit = 10 * 1024 * 1024

export default function ComplaintAttachments({ scope, canManageInternal = false, anonymous = false, onChanged, liveVersion = 0, readOnly = false }: {
  scope: AttachmentScope
  canManageInternal?: boolean
  anonymous?: boolean
  onChanged?: () => void
  /** Grows when the complaint changed elsewhere, so the list is read again. */
  liveVersion?: number
  /** Files can be listed and downloaded but not added or removed. */
  readOnly?: boolean
}) {
  const confirm = useConfirm()
  const organizationId = scope.kind === 'staff' ? scope.organizationId : undefined
  const complaintId = scope.kind === 'staff' ? scope.complaintId : undefined
  const reference = scope.kind === 'public' ? scope.reference : undefined
  const guestToken = scope.kind === 'public' ? scope.guestToken : undefined
  const target = useMemo<AttachmentScope>(() => reference === undefined
    ? { kind: 'staff', organizationId: organizationId!, complaintId: complaintId! }
    : { kind: 'public', reference, guestToken }, [organizationId, complaintId, reference, guestToken])
  const [attachments, setAttachments] = useState<ComplaintAttachment[]>([])
  const [loading, setLoading] = useState(true)
  const [loadFailed, setLoadFailed] = useState(false)
  const [refreshCount, setRefreshCount] = useState(0)
  const [action, setAction] = useState<'upload' | 'download' | 'delete'>()
  const [progress, setProgress] = useState<number | null>(null)
  const [error, setError] = useState<string>()
  const [failure, setFailure] = useState<unknown>()
  const [feedback, setFeedback] = useState<string>()
  const [file, setFile] = useState<File>()
  const [visibility, setVisibility] = useState<'Public' | 'Internal'>('Public')
  const fileRef = useRef<HTMLInputElement>(null)
  const fieldId = useId()

  useEffect(() => {
    const controller = new AbortController()
    void getComplaintAttachments(target, controller.signal)
      .then((rows) => { if (!controller.signal.aborted) setAttachments(rows) })
      .catch(() => { if (!controller.signal.aborted) setLoadFailed(true) })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [target, refreshCount, liveVersion])

  function retryList() {
    setLoading(true)
    setLoadFailed(false)
    setRefreshCount((count) => count + 1)
  }

  async function upload() {
    if (!file || action || loading) return
    setError(undefined)
    setFailure(undefined)
    setFeedback(undefined)
    if (!/\.(pdf|png|jpe?g|txt)$/i.test(file.name) || file.size === 0 || file.size > fileLimit) {
      setError('Choose a non-empty PDF, PNG, JPEG, or TXT file up to 10 MB.')
      return
    }
    setAction('upload')
    setProgress(null)
    try {
      const created = await uploadComplaintAttachment(target, file, visibility, setProgress)
      setAttachments((rows) => [...rows.filter((row) => row.id !== created.id), created])
      setFile(undefined)
      if (fileRef.current) fileRef.current.value = ''
      setFeedback(`${created.originalFileName} was uploaded.`)
      if (loadFailed) retryList()
      onChanged?.()
    } catch (caught) {
      setFailure(caught)
      const response = axios.isAxiosError<{ message?: string }>(caught) ? caught.response : undefined
      setError(response?.status === 400 || response?.status === 409
        ? response.data?.message ?? 'The attachment did not pass validation.'
        : response?.status === 404 ? 'This complaint is no longer accessible.'
          : 'Unable to upload the attachment. Try again.')
    } finally {
      setAction(undefined)
    }
  }

  async function download(attachment: ComplaintAttachment) {
    setAction('download')
    setError(undefined)
    setFailure(undefined)
    try {
      const blob = await downloadComplaintAttachment(target, attachment.id)
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = url
      link.download = attachment.originalFileName
      link.click()
      window.setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (caught) {
      setFailure(caught)
      setError('Unable to download this attachment. It may no longer be available.')
    } finally {
      setAction(undefined)
    }
  }

  async function remove(attachment: ComplaintAttachment) {
    if (target.kind !== 'staff') return
    if (!await confirm({ title: 'Delete attachment?', message: `${attachment.originalFileName} will be removed from this complaint.`, confirmLabel: 'Delete', destructive: true })) return
    setAction('delete')
    setError(undefined)
    setFailure(undefined)
    try {
      await deleteComplaintAttachment(target, attachment.id)
      setAttachments((rows) => rows.filter((row) => row.id !== attachment.id))
      setFeedback('Attachment deleted.')
      onChanged?.()
    } catch (caught) {
      setFailure(caught)
      setError('Unable to delete this attachment.')
    } finally {
      setAction(undefined)
    }
  }

  return (
    <WorkspacePanel title={target.kind === 'public' ? 'Evidence and attachments' : 'Attachments'}>
      {!readOnly && <>
      <p id={`${fieldId}-rules`} className="workspace-meta">
        PDF, PNG, JPEG, or UTF-8 text. Up to 10 MB per file, with a retained limit of 20 files and 50 MB per complaint.
        {target.kind === 'public' && ' Your uploads are visible to the staff working on this complaint.'}
        {' '}Location, device and other hidden details are removed from photos.
      </p>
      {anonymous && <p id={`${fieldId}-anonymous`} className="workspace-meta">
        To protect your anonymity, file names are replaced with generic names. PDF and text files are kept exactly as
        you upload them, and a PDF can contain personal details such as the author&apos;s name, so check it before you
        upload it.
      </p>}
      <form className="workspace-filters" onSubmit={(event) => { event.preventDefault(); void upload() }}>
        <label htmlFor={fieldId} className="grow">Choose a file
          <input id={fieldId} ref={fileRef} type="file" accept=".pdf,.png,.jpg,.jpeg,.txt"
            aria-describedby={anonymous ? `${fieldId}-rules ${fieldId}-anonymous` : `${fieldId}-rules`} disabled={Boolean(action)}
            onChange={(event) => setFile(event.target.files?.[0])} className="form-input" />
        </label>
        {canManageInternal && <div className="workspace-field">
          <label htmlFor={`${fieldId}-visibility`}>Visibility</label>
          <select id={`${fieldId}-visibility`} value={visibility} disabled={Boolean(action)} className="form-input"
            onChange={(event) => setVisibility(event.target.value as 'Public' | 'Internal')}>
            <option value="Public">Public</option><option value="Internal">Internal · staff only</option>
          </select>
        </div>}
        <button type="submit" className="primary-button" disabled={!file || Boolean(action) || loading}>
          <Upload size={16} aria-hidden="true" />Upload file
        </button>
      </form>
      </>}
      {action === 'upload' && (
        <div>
          <p className="workspace-meta" role="status">{progress === 100 ? 'Upload received. Validating and saving…' : 'Uploading attachment…'}</p>
          <progress aria-label="Attachment upload progress" className="w-full" max={100} value={progress ?? undefined} />
        </div>
      )}
      {feedback && <p className="setup-success" role="status">{feedback}</p>}
      {error && <p className="workspace-error" role="alert">{error}<ErrorReference error={failure} /></p>}
      {loading ? <Skeleton label="Loading attachments…" rows={2} />
        : loadFailed ? <WorkspaceError message="Unable to load attachments." onRetry={retryList} />
          : attachments.length === 0 ? <EmptyState title="No attachments have been uploaded" />
            : <ul className="workspace-rows">
              {attachments.map((attachment) => (
                <li key={attachment.id}>
                  <div className="min-w-0">
                    <p className="workspace-record-link break-all">{attachment.originalFileName}</p>
                    <p className="workspace-meta">{attachment.visibility === 'Internal' ? 'Internal · staff only' : 'Public'} · {(attachment.sizeBytes / 1024 / 1024).toFixed(2)} MB</p>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    <button type="button" className="workspace-secondary" disabled={Boolean(action)}
                      aria-label={`Download ${attachment.originalFileName}`} onClick={() => void download(attachment)}>
                      <Download size={16} aria-hidden="true" />Download
                    </button>
                    {target.kind === 'staff' && <button type="button" className="workspace-secondary" disabled={Boolean(action)}
                      aria-label={`Delete ${attachment.originalFileName}`} onClick={() => void remove(attachment)}>
                      <Trash2 size={16} aria-hidden="true" />Delete
                    </button>}
                  </div>
                </li>
              ))}
            </ul>}
    </WorkspacePanel>
  )
}
