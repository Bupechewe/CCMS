# Complaint intake and tracking API

Errors, retries (`Idempotency-Key`), limits and the tracking credential are described in [API-CONVENTIONS.md](API-CONVENTIONS.md).

## Organization policy

`GET` and `PUT /api/organizations/{organizationId}/complaint-submission-settings`, for Owners and organization administrators.

```json
{
  "allowRegisteredSubmissions": true,
  "allowGuestSubmissions": false,
  "allowAnonymousSubmissions": false,
  "anonymousRetentionDays": 365
}
```

Registered submissions start enabled; guest and anonymous submissions start disabled. Anonymous retention is 1 to 3650 days. A body that leaves out the anonymous fields keeps their current values. Changes are audited.

## Public portal

Before showing the form: `GET /api/public/organizations/{slug}/submission-options`, `/categories` and `/departments`, and `GET /api/public/organizations/{slug}/legal/{kind}` for the privacy and terms texts.

`POST /api/public/organizations/{slug}/complaints`

| Field | Notes |
| --- | --- |
| `submissionMode` | `registered`, `guest` or `anonymous`. If omitted, a signed-in caller is registered and anyone else is a guest. |
| `subject` | 1 to 200 characters. |
| `description` | 1 to 5000 characters. |
| `categoryId`, `departmentId` | Optional. |
| `guestName`, `guestEmail` | Required for guests, refused in anonymous mode. |
| `acceptedTerms` | The version key of the terms accepted on the form. |

The registered mode needs a signed-in, email-confirmed account; it does not need membership of the organization. A mode the organization does not allow is refused with 403. The response is 201 with an opaque `CMP-` reference, never the database id. Guest and anonymous submissions also receive a private tracking credential, shown this once.

## Member submission

`POST /api/organizations/{organizationId}/complaints` with `subject`, `description`, `categoryId`, `departmentId`. Any active member, when registered submissions are accepted. The submitter is always taken from the sign-in.

## Tracking

| Route | Who |
| --- | --- |
| `GET /api/me/complaints` and `/api/me/complaints/{reference}` | The signed-in submitter. |
| `GET /api/public/complaints/{reference}/guest` | Holder of the credential. |
| `POST /api/public/complaints/{reference}/guest/revoke` | Holder of the credential. |
| `GET /api/public/complaints/{reference}/timeline` | Either. |

The credential lasts 30 days, or the anonymous retention period if that is shorter. Only its hash is stored. When anonymous content reaches its retention date, the text is cleared, the credential is revoked and the files are removed by the attachment retention job; the record's metadata stays for reporting and audit.
