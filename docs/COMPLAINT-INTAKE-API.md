# Complaint Intake API (v7)

## Organization policy

`GET /api/organizations/{organizationId}/complaint-submission-settings`

`PUT /api/organizations/{organizationId}/complaint-submission-settings`

Both endpoints require an authenticated active Owner or OrganizationAdministrator membership. The PUT body is:

```json
{
  "allowRegisteredSubmissions": true,
  "allowGuestSubmissions": false
}
```

Registered submissions default to enabled to preserve the existing API behavior. Guest submissions default to disabled and must be explicitly enabled by the organization. Policy changes create an organization audit event.

## Existing member-only endpoint

`POST /api/organizations/{organizationId}/complaints` remains authenticated and requires an active organization membership. It now honors `AllowRegisteredSubmissions` and returns a generated public reference alongside its existing response fields.

## Public portal endpoint

`POST /api/public/organizations/{slug}/complaints` accepts either a confirmed, active authenticated account or an anonymous guest. The account does not need organization membership for this portal route. The organization must be active.

Registered account request:

```json
{
  "subject": "Service issue",
  "description": "Description of the issue."
}
```

Guest request (only when guest intake is enabled):

```json
{
  "subject": "Service issue",
  "description": "Description of the issue.",
  "guestName": "Example Person",
  "guestEmail": "person@example.com"
}
```

The endpoint returns HTTP 201 and an opaque `CMP-` reference. It does not return the sequential database ID. Public references are not authentication credentials; a future guest-tracking endpoint must require a separate secret or verified challenge.

Public intake is limited to 20 requests per source IP per minute. This initial limit is a baseline abuse control and should be supplemented before production exposure.
