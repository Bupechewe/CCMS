# Accounts API

Request fields and behaviour for sign-in and account routes. Session rules are in [API-CONVENTIONS.md](API-CONVENTIONS.md).

## Rules

- Passwords are 8 to 128 characters with an upper-case letter, a lower-case letter, a digit and a symbol.
- Five wrong passwords lock the account for five minutes (423). An unknown email and a wrong password get the same answer.
- Emailed codes have six digits, last 20 minutes, allow five attempts and can be requested again after 60 seconds.
- A suspended account or a pending deletion is disclosed only to someone who gives the right password, and only while the account is not locked.

## Registration and sign-in

| Route | Body | Notes |
| --- | --- | --- |
| `POST /api/auth/register` | `fullName`, `email`, `password`, `confirmPassword`, `acceptedTerms`, optional `invitationToken`, `continueTo` | Sends a verification link. `continueTo` must be a path on the same site. |
| `POST /api/auth/confirm-email` | the values from the emailed link | Required before sign-in. |
| `POST /api/auth/resend-verification` | `email` | |
| `POST /api/auth/login` | `email`, `password` | 403 `account_suspended` or `deletion_pending` as above. |

## Password reset and recovery

| Route | Body |
| --- | --- |
| `POST /api/auth/forgot-password` | `email` |
| `POST /api/auth/reset-password` | `email`, `code`, `newPassword`, `confirmPassword` |
| `POST /api/auth/recover/start` | `email`, `backupCode`, `newEmail` |
| `POST /api/auth/recover/complete` | the three above plus `emailCode`, `newPassword`, `confirmPassword` |

`resend-verification`, `forgot-password` and `recover/start` answer with the same body whether or not the account exists, and they answer before any email is sent. The lookup and the sending happen on an in-process queue, so response time does not show which addresses are registered. If the server stops abruptly, a queued email can be lost; the person asks again.

## The signed-in account

- `GET /api/me` returns the profile, account state and active memberships with their permissions.
- `POST /api/me/backup-codes` (`currentPassword`) returns ten recovery codes once.
- `POST /api/me/deletion` (`currentPassword`) deactivates the account at once and anonymizes it after `AccountDeletion:GraceDays` (30). `POST /api/auth/cancel-deletion` (`email`, `password`) cancels within that period. Owners hand over their organizations and handlers' open complaints are dealt with first; `GET /api/me/deletion` lists what is in the way.
- While a password change or terms acceptance is outstanding, most routes answer 403 with `password_change_required` or `terms_acceptance_required`.
