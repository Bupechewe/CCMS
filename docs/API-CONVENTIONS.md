# API conventions

Rules that apply across the API. The routes themselves are listed in [API-ENDPOINTS.md](API-ENDPOINTS.md).

## Addresses and formats

- Every route starts with `/api`. Request and response bodies are JSON, except file uploads and downloads.
- Times are UTC. Reports group days in the Africa/Lusaka zone and name the zone in the response.
- Every response carries an `X-Correlation-ID` header. The same value is written on every log line of that request.
- Every `/api` response is sent with `Cache-Control: private, no-store`, and the server does not name its software.
- Swagger is available at `/swagger` in the Development environment only.
- The live updates hub is at `/api/hubs/live`. It sends small signals; the web application then reloads the data through the normal routes.
- `GET /api/health` and `GET /api/health/database` need no sign-in and report status only.

## Errors

Every error is `application/problem+json` with the same fields:

| Field | Meaning |
| --- | --- |
| `type` | A link naming the HTTP status. |
| `title` | The name of the status. |
| `status` | The HTTP status number. |
| `code` | A stable machine-readable name. |
| `message` | A plain sentence that can be shown to the person. |
| `errors` | Field errors (field name to a list of messages), when there are any. |
| `detail` | Extra text, only on some errors. |
| `errorReference` | The correlation id. Quote it when reporting a problem. |

Unexpected errors return a generic message and never include internal details.

| Status | Default `code` | When |
| --- | --- | --- |
| 400 | `bad_request`, or `validation_failed` when there are field errors | The request is not valid. |
| 401 | `not_authenticated` | Not signed in, or the session has ended. |
| 403 | `forbidden` | Signed in, but not allowed. |
| 404 | `not_found` | Not found, or not visible to this caller. |
| 405 | `method_not_allowed` | The method is not supported on that route. |
| 409 | `conflict` | The action conflicts with the current state. |
| 410 | `gone` | A file is no longer available. |
| 413 | `payload_too_large` | The request is too large. |
| 415 | `unsupported_media_type` | The content type is not supported. |
| 423 | `account_locked` | Too many wrong passwords; try again later. |
| 429 | `rate_limited` | Too many requests. |
| 500 | `server_error` | Unexpected error. |
| 503 | `service_unavailable` | The service cannot answer for now. |

Some errors carry a more specific code, for example `invalid_credentials`, `cross_site_request`, `account_suspended`, `deletion_pending`, `password_change_required`, `terms_acceptance_required` and the retry codes below.

## Sessions

- `POST /api/auth/login` returns `accessToken`, `tokenType`, `expiresAt` and the signed-in `user`. The access token lasts 30 minutes and is sent as `Authorization: Bearer <token>`. The web application keeps it in memory only.
- The same response sets the `ccms_refresh` cookie (HttpOnly, Secure, SameSite=Strict, path `/api/auth/refresh`).
- `POST /api/auth/refresh` returns a new access token and replaces the cookie. It needs the header `X-CCMS-Session: 1`, and a request that the browser marks as coming from another site is refused.
- A refresh token works once. Presenting a used one ends that session and is recorded.
- A session ends after `Sessions:RefreshTokenDays` (7) without use, and at the latest `Sessions:AbsoluteDays` (30) after sign-in.
- Signing out (`POST /api/me/sessions/revoke`), changing or resetting a password, suspension and account deletion end every session of the account at once. Access tokens are checked against the account on each request.
- Only the refresh route reads a cookie, so the other routes need no cross-site request token.

## Safe retries: `Idempotency-Key`

These create routes accept the header:

- `POST /api/organizations/{organizationId}/complaints`
- `POST /api/public/organizations/{slug}/complaints`
- `POST /api/organizations/{organizationId}/complaints/{complaintId}/messages`
- `POST /api/public/complaints/{reference}/messages`
- `POST /api/organizations/{organizationId}/complaints/{complaintId}/attachments`
- `POST /api/public/complaints/{reference}/attachments`

The key is 16 to 100 letters, digits, hyphens or underscores. Sending the same request again with the same key returns the first result with the header `Idempotency-Replayed: true` and creates nothing. Requests without the header behave as ordinary creates. Results are kept for `Idempotency:RetentionHours` (24).

| Status and `code` | Meaning |
| --- | --- |
| 400 `idempotency_key_invalid` | The key has the wrong length or characters. |
| 409 `idempotency_key_reused` | The key was already used for different content. |
| 409 `idempotency_in_progress` | An identical request is still being processed. |
| 409 `idempotency_result_unavailable` | The request completed earlier but its result can no longer be read. |

## Rate limits

Requests per minute. Limits are held in memory by one server instance and reset on restart.

| Policy | Limit | Counted per |
| --- | --- | --- |
| `sign-in` | 60, and 10 for any one email address | IP address; email address |
| `code-requests` | 10 | IP address |
| `code-checks` | 10 | IP address |
| `refresh` | 120 | IP address |
| `auth` | 20 | IP address |
| `public-intake` | 20 | IP address |
| `attachments` | 30 | IP address |
| `client-errors` | 10 | IP address |
| `live` | 120 | IP address |
| `search` | 60 | Signed-in account |
| `queue-search` | 60, only when a search term is given | Signed-in account |
| `admin-email` | 6 | Platform administrator |
| `export` | 20 | Signed-in account |

Behind a proxy, set the trusted proxy as described in [HOSTING-SETTINGS.md](HOSTING-SETTINGS.md), or every visitor shares one address.

## Paging

- Lists are paged. Where `page` and `pageSize` are accepted, `pageSize` is 1 to 100.
- `GET /api/organizations/{organizationId}/complaints` puts the total in the `X-Total-Count` header.
- The work queue and the personal complaint list return 20 items a page with `hasMore`.
- Notification lists take `limit`, 1 to 100.

## Tracking credential

People who are not signed in reach their own complaint under `/api/public/complaints/{reference}/...` by sending the private credential in `X-Guest-Access-Token`. The reference alone never gives access, and a wrong, expired or revoked credential gets the same "not found" answer.
