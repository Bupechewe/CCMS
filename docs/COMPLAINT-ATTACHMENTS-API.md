# Complaint Attachments API

Attachments are stored as private files outside the API web root. SQL Server stores only metadata, integrity hashes, authorization scope and lifecycle timestamps. The API never exposes a physical storage path or a direct public file URL.

## File policy

- One file per request, in a multipart form field named `file`.
- Maximum file size: 10 MiB per file; each complaint may retain up to 20 attachments and 50 MiB in total. Soft-deleted files continue to count until their retention purge completes.
- Accepted extensions and server-selected media types: PDF (`application/pdf`), PNG (`image/png`), JPEG (`image/jpeg`) and UTF-8 plain text (`text/plain; charset=utf-8`).
- The API checks file signatures for PDF, PNG and JPEG and rejects extension/content mismatches. SVG, HTML, archives and office documents are not accepted.
- Original file names are reduced to a safe leaf name. Storage keys are 256-bit random values and are never derived from user input.
- SHA-256 is calculated while the file is streamed to storage.
- A composite database foreign key enforces that an attachment's `OrganizationId` matches the organization that owns its `ComplaintId`; a second organization foreign key independently validates the tenant record.
- Download responses use `Content-Disposition: attachment`, `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-store`.

## Organization staff endpoints

- `GET /api/organizations/{organizationId}/complaints/{complaintId}/attachments`
- `POST /api/organizations/{organizationId}/complaints/{complaintId}/attachments?visibility=Public`
- `GET /api/organizations/{organizationId}/complaints/{complaintId}/attachments/{attachmentId}/download`
- `DELETE /api/organizations/{organizationId}/complaints/{complaintId}/attachments/{attachmentId}?reason=...`

Upload uses `multipart/form-data` with exactly one field named `file`. `visibility` may be `Public` or `Internal`; it defaults to `Public`.

Owners and organization administrators can manage attachments on organization complaints. ComplaintHandlers can access only complaints currently assigned to them. The person who submitted a complaint cannot use the staff routes for it; they use the complainant-facing routes below. Legacy read-only members do not receive upload/delete privileges. Both upload routes accept `Idempotency-Key` (see [API-CONVENTIONS.md](API-CONVENTIONS.md)).

## Complainant-facing endpoints

- `GET /api/public/complaints/{reference}/attachments`
- `POST /api/public/complaints/{reference}/attachments`
- `GET /api/public/complaints/{reference}/attachments/{attachmentId}`
- `DELETE /api/public/complaints/{reference}/attachments/{attachmentId}`

Registered complainants must authenticate as the original submitter. Guest complainants must provide the existing guest credential in `X-Guest-Access-Token`. A public complaint reference is only a locator and is never sufficient authorization. Public endpoints expose only `Public` attachments. Public uploads are always `Public`; clients cannot request `Internal` visibility.

## Deletion and retention

Deletion is a soft-delete operation. It records the deletion timestamp, actor and optional reason, hides the attachment from all list/download endpoints, updates the complaint timestamp and appends an organization audit event. The file remains private in storage for the configured retention period (30 days by default). A hosted retention worker runs every six hours, removes expired file bytes and clears the storage key while preserving the metadata/audit record. Failed purge operations are logged and retried on a later run.

Configuration:

```json
{
  "AttachmentStorage": {
    "RootPath": "../../ccms-private-storage",
    "RetentionDays": 30
  }
}
```

`RootPath` may be absolute or relative to the API content root and must resolve outside `wwwroot`. On Unix, the storage directory is restricted to owner read/write/execute permissions (0700). In production, provision a private persistent volume with appropriate filesystem permissions, backup and encryption-at-rest controls. This local filesystem adapter is single-instance storage; multi-instance deployment requires a shared private object-storage implementation behind `IAttachmentStorage`.

## Operational security limitations

There is no malware scanning, content disarm and reconstruction, or image and PDF previews. Uploaded files are served only as downloads, but production deployment should integrate malware scanning and encrypted persistent storage before accepting untrusted uploads at scale. The rate limiter is in-process and IP-partitioned; distributed deployments need a distributed limiter or gateway enforcement.
