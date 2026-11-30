# Complaint Communication API

All messages are append-only communication records scoped to both `OrganizationId` and `ComplaintId`. Message bodies are limited to 5,000 characters. Timestamps are recorded in UTC by the API.

## Staff communication

`GET /api/organizations/{organizationId}/complaints/{complaintId}/messages`

`POST /api/organizations/{organizationId}/complaints/{complaintId}/messages`

Requires an authenticated, active, email-confirmed organization member with complaint-level visibility. Owners and organization administrators may communicate on organization complaints. Complaint handlers may communicate only on complaints assigned to them. Complainants may view public messages and submit responses only on their own registered complaints.

Request:

```json
{
  "body": "We have started investigating this issue.",
  "messageType": "PublicReply"
}
```

Staff message types:

- `PublicReply`: visible to staff and the complainant.
- `InternalNote`: visible only to authorized staff; never included in complainant-facing responses.

A registered complainant may submit `ComplainantResponse` for their own complaint. Staff cannot use this type to impersonate a complainant.

## Complainant-facing communication

`GET /api/public/complaints/{reference}/messages`

`POST /api/public/complaints/{reference}/messages`

Registered complainants must authenticate as the original submitter. Guest complainants must supply `X-Guest-Access-Token`; the public reference alone is not an access credential. Guest access must be active and unexpired. These endpoints return only `PublicReply` and `ComplainantResponse` records. Attempts to submit an `InternalNote` through the public API are rejected.

Public request:

```json
{
  "body": "Here is the additional information you requested."
}
```

## Security and data integrity

- Every query and write is scoped by organization and complaint.
- Staff handler access is checked against the current assignee on every request.
- Internal notes are filtered at the database query for complainant-facing reads.
- Guest credentials are hashed before lookup and are never stored in message rows.
- Message records have foreign keys to the organization, complaint, and optional user author, plus a database check constraint for supported message types.
- Message ordering is deterministic by `CreatedAt`, then `Id`.
