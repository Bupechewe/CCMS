# API endpoint list

Every route of the API (130 in total), taken from the controllers. Rules shared by all of them (errors, sessions, retries, limits) are in [API-CONVENTIONS.md](API-CONVENTIONS.md). In Development, Swagger at `/swagger` shows the request and response bodies.

"Limit" names the rate limit policy; the numbers are in the conventions document.

## Sign-in and account recovery

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `POST /api/auth/register` | Create an account and send the verification email. | Anyone, signed in or not. | auth |
| `POST /api/auth/confirm-email` | Confirm an email address with the emailed link. | Anyone, signed in or not. | auth |
| `POST /api/auth/resend-verification` | Send the verification email again. The answer never says whether the account exists. | Anyone, signed in or not. | code-requests |
| `POST /api/auth/forgot-password` | Email a six-digit password reset code. The answer never says whether the account exists. | Anyone, signed in or not. | code-requests |
| `POST /api/auth/reset-password` | Set a new password with the emailed code. | Anyone, signed in or not. | code-checks |
| `POST /api/auth/recover/start` | Begin account recovery with a recovery code: a confirmation code goes to the new email. | Anyone, signed in or not. The answer is the same whatever the details are. | code-requests |
| `POST /api/auth/recover/complete` | Finish account recovery: use up the recovery code, set the new email and password. | Anyone, signed in or not. | code-checks |
| `POST /api/auth/login` | Sign in and receive an access token. | Anyone, signed in or not. | sign-in |
| `POST /api/auth/cancel-deletion` | Cancel a pending account deletion, proving ownership with the email and password. | Anyone, signed in or not. Anything but a cancellable account and its password gets the same answer. | sign-in |
| `POST /api/auth/refresh` | Exchange the refresh cookie for a new access token and a new refresh cookie. | A signed-in browser. Needs its refresh cookie and the X-CCMS-Session header. | refresh |

## Your account

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/me` | The signed-in account and its organizations. | Any signed-in account. |  |
| `PATCH /api/me/profile` | Change the display name. | Any signed-in account. |  |
| `POST /api/me/password` | Change the password and end other sessions. | Any signed-in account. | auth |
| `POST /api/me/sessions/revoke` | Sign out everywhere. | Any signed-in account. |  |
| `GET /api/me/backup-codes` | How many unused recovery codes the account has. | Any signed-in account. |  |
| `POST /api/me/backup-codes` | Create ten new recovery codes, shown this once. Earlier codes stop working. | Any signed-in account, confirming its password. | auth |
| `GET /api/me/deletion` | What deleting the account would involve: the grace period and any duties to hand over first. | Any signed-in account. |  |
| `POST /api/me/deletion` | Delete the account: it is deactivated at once and anonymized after the grace period. | Any signed-in account, confirming its password. | auth |

## Terms acceptance

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/me/terms` | The terms this account still has to accept. | Any signed-in account. |  |
| `POST /api/me/terms/accept` | Accept the terms that were shown. | Any signed-in account. |  |

## First-use checklist

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/me/checklist` | One checklist for each kind of role the account holds, with progress. | Any signed-in account; only its own. |  |
| `PUT /api/me/checklist/{role}/steps/{step}` | Tick or untick a step the system cannot detect. | Any signed-in account; only its own. |  |
| `POST /api/me/checklist/{role}/dismiss` | Hide a checklist. | Any signed-in account; only its own. |  |
| `POST /api/me/checklist/{role}/replay` | Show a checklist again from the start. | Any signed-in account; only its own. |  |

## Your notifications

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/me/notifications` | Your notifications from every organization and your own complaints, newest first. | Any signed-in account, for its own items. |  |
| `GET /api/me/notifications/unread-count` | How many of your notifications are unread. | Any signed-in account, for its own items. |  |
| `POST /api/me/notifications/{notificationId}/open` | Open a notification: marks it read and says where it leads, if you may still go there. | Any signed-in account, for its own items. |  |
| `PATCH /api/me/notifications/{notificationId}/read` | Mark one of your notifications as read. | Any signed-in account, for its own items. |  |
| `POST /api/me/notifications/read-all` | Mark all of your notifications as read. | Any signed-in account, for its own items. |  |
| `GET /api/me/notifications/preferences` | Your choices for updates on complaints in organizations you do not belong to. | Any signed-in account. |  |
| `PUT /api/me/notifications/preferences` | Change those choices. | Any signed-in account. |  |

## Organizations

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations` | Your organizations and what you may do in each. | Any signed-in account. |  |
| `GET /api/organizations/{organizationId}` | One of your organizations. | Any member of the organization. |  |
| `POST /api/organizations` | Create an organization; the caller becomes its Owner. | Any signed-in account. | auth |

## Organization setup

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `POST /api/organizations/{organizationId}/setup/complete` | Mark the organization's setup as finished. | Owner of the organization only. |  |

## Organization profile and priority labels

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/profile` | The organization profile. | Owner or Administrator of the organization. |  |
| `PUT /api/organizations/{organizationId}/profile` | Change the organization profile. | Owner or Administrator of the organization. |  |
| `GET /api/organizations/{organizationId}/priority-options` | Priority labels. | Owner, Administrator, ComplaintHandler or Member. |  |
| `PUT /api/organizations/{organizationId}/priority-options` | Change priority labels. | Owner or Administrator of the organization. |  |

## Members, ownership and invitations

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/members/{membershipId?}` | List members, or one member when an id is given. | Owner or Administrator of the organization. |  |
| `PATCH /api/organizations/{organizationId}/members/{membershipId}/role` | Change a member's role. | Owner or Administrator of the organization. Only the Owner may grant Administrator. |  |
| `DELETE /api/organizations/{organizationId}/members/{membershipId}` | Deactivate a membership. | Owner or Administrator of the organization. |  |
| `POST /api/organizations/{organizationId}/members/{membershipId}/reactivate` | Reactivate a membership. | Owner or Administrator of the organization. |  |
| `POST /api/organizations/{organizationId}/ownership/transfer` | Hand ownership to another member. | Owner of the organization only. |  |
| `POST /api/organizations/{organizationId}/invitations` | Invite someone by email. | Owner or Administrator of the organization. | auth |
| `GET /api/organizations/{organizationId}/invitations` | List invitations. | Owner or Administrator of the organization. |  |
| `DELETE /api/organizations/{organizationId}/invitations/{invitationId}` | Revoke an invitation. | Owner or Administrator of the organization. |  |
| `POST /api/public/invitations/preview` | What an invitation link offers. | Anyone holding the invitation token. | auth |
| `POST /api/organizations/invitations/accept` | Accept an invitation. | The signed-in account with the invited email address. | auth |

## Departments

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/departments` | List departments. | Owner or Administrator of the organization. |  |
| `POST /api/organizations/{organizationId}/departments` | Add a department. | Owner or Administrator of the organization. |  |
| `PUT /api/organizations/{organizationId}/departments/{departmentId}` | Change a department. | Owner or Administrator of the organization. |  |

## Categories

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/categories` | List complaint categories. | Owner or Administrator of the organization. |  |
| `POST /api/organizations/{organizationId}/categories` | Add a complaint category. | Owner or Administrator of the organization. |  |
| `PUT /api/organizations/{organizationId}/categories/{categoryId}` | Change a complaint category. | Owner or Administrator of the organization. |  |

## Workflows

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/workflows` | List workflows with their states and transitions. | Owner or Administrator of the organization. |  |
| `PATCH /api/organizations/{organizationId}/workflows/states/{stateId}/lifecycle-stage` | Set which lifecycle stage a workflow state belongs to. | Owner or Administrator of the organization. |  |

## Workflow publication

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `POST /api/organizations/{organizationId}/workflows/publish` | Publish a new complaint workflow. | Owner or Administrator of the organization. |  |

## Service deadline policy

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/sla-policy` | The service deadline policy. | Owner or Administrator of the organization. |  |
| `PUT /api/organizations/{organizationId}/sla-policy` | Create or change the service deadline policy. | Owner or Administrator of the organization. |  |

## Organization audit log

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/audit-events` | The organization's audit log. | Owner or Administrator of the organization. |  |

## Reports and exports

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/reports/filters` | The choices available when filtering reports. | Owner or Administrator of the organization. |  |
| `GET /api/organizations/{organizationId}/reports/summary` | Counts and performance for a date range. | Owner or Administrator of the organization. |  |
| `GET /api/organizations/{organizationId}/reports/export` | The report as a CSV, Excel or PDF file, with the same filters. Every export is recorded. | Owner or Administrator of the organization. | export |

## Organization notifications

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/notifications` | Your notifications, newest first. | Any active member of the organization, for their own items. |  |
| `GET /api/organizations/{organizationId}/notifications/unread-count` | How many of your notifications are unread. | Any active member of the organization, for their own items. |  |
| `PATCH /api/organizations/{organizationId}/notifications/{notificationId}/read` | Mark one of your notifications as read. | Any active member of the organization, for their own items. |  |

## Organization notification choices

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/notifications/preferences` | Your notification choices. | Any active member of the organization, for their own items. |  |
| `PUT /api/organizations/{organizationId}/notifications/preferences` | Change your notification choices. | Any active member of the organization, for their own items. |  |

## Privacy and terms texts

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/public/legal/{kind}` | The platform's draft privacy or terms text. | Anyone, signed in or not. |  |
| `GET /api/public/organizations/{slug}/legal/{kind}` | The privacy or terms text that applies to an organization. | Anyone, signed in or not. | public-intake |
| `GET /api/organizations/{organizationId}/legal` | An organization's current wording and its published versions. | Owner or Administrator of the organization. |  |
| `POST /api/organizations/{organizationId}/legal/{kind}` | Publish and confirm a new version of the organization's privacy or terms text. | Owner or Administrator of the organization. |  |

## Public portal configuration

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/public/organizations/{slug}/submission-options` | What an organization's public portal accepts. | Anyone, signed in or not. | public-intake |
| `GET /api/public/organizations/{slug}/categories` | Active categories for the public form. | Anyone, signed in or not. | public-intake |
| `GET /api/public/organizations/{slug}/departments` | Active departments for the public form. | Anyone, signed in or not. | public-intake |

## Complaint intake and tracking

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/complaint-submission-settings` | Which kinds of submission the organization accepts. | Owner or Administrator of the organization. |  |
| `PUT /api/organizations/{organizationId}/complaint-submission-settings` | Change which kinds of submission are accepted. | Owner or Administrator of the organization. |  |
| `POST /api/public/organizations/{slug}/complaints` | Submit a complaint through an organization's public portal. | Anyone, in the modes the organization allows. The registered mode needs A signed-in, email-confirmed account. | public-intake |
| `GET /api/public/complaints/{reference}/guest` | Status of a complaint, by tracking credential. | Anyone holding the private tracking credential. | public-intake |
| `GET /api/me/complaints/{reference}` | Status of one of your own complaints. | The signed-in account that submitted the complaint. |  |
| `POST /api/public/complaints/{reference}/guest/revoke` | Revoke a tracking credential. | Anyone holding the private tracking credential. | public-intake |

## Complaints

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `POST /api/organizations/{organizationId}/complaints` | Submit a complaint as a member. | Any active member, when the organization accepts registered submissions. |  |
| `GET /api/organizations/{organizationId}/complaints` | List complaints, newest first. The total is in the X-Total-Count header. | Owner, Administrator or read-only Member (all complaints); ComplaintHandler (assigned only). Your own submissions are left out. |  |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}` | One complaint and what the caller may do with it. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |
| `PATCH /api/organizations/{organizationId}/complaints/{complaintId}/assignment` | Assign or unassign a handler. | Owner or Administrator of the organization. Never the person who submitted the complaint. |  |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/assignment-history` | Who the complaint has been assigned to. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |
| `PATCH /api/organizations/{organizationId}/complaints/{complaintId}/status` | Move a complaint to another workflow state. | Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint. |  |
| `PATCH /api/organizations/{organizationId}/complaints/{complaintId}/priority` | Change a complaint's priority. | Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint. |  |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/lifecycle-history` | Workflow state changes. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/priority-history` | Priority changes. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |

## Classification

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `PUT /api/organizations/{organizationId}/complaints/{complaintId}/classification` | Set a complaint's category and department. | Owner or Administrator of the organization. Never the person who submitted the complaint. |  |

## Queue and dashboard

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/work-queue` | A filtered work queue. | Owner, Administrator or Member (all complaints); ComplaintHandler (assigned only). | queue-search |
| `GET /api/organizations/{organizationId}/workspace` | Dashboard counts and priority work. | Owner, Administrator or Member (all complaints); ComplaintHandler (assigned only). |  |
| `GET /api/organizations/{organizationId}/workspace/activity` | Recent activity for the dashboard. | Owner, Administrator or Member (all complaints); ComplaintHandler (assigned only). Administration events need audit-log permission. |  |
| `GET /api/me/complaints` | Your own complaints across organizations. | Any signed-in account. |  |

## Messages

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/messages` | List a complaint's messages and, for staff, internal notes. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |
| `POST /api/organizations/{organizationId}/complaints/{complaintId}/messages` | Send a reply or add an internal note. | Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint. |  |
| `GET /api/public/complaints/{reference}/messages` | List the messages visible to the person who complained. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |
| `POST /api/public/complaints/{reference}/messages` | Reply as the person who complained. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |

## Attachments

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/attachments` | List a complaint's files. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. | attachments |
| `POST /api/organizations/{organizationId}/complaints/{complaintId}/attachments` | Upload a file to a complaint. | Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint. | attachments |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/attachments/{attachmentId}/download` | Download a file. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. | attachments |
| `DELETE /api/organizations/{organizationId}/complaints/{complaintId}/attachments/{attachmentId}` | Delete a file. | Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint. | attachments |
| `GET /api/public/complaints/{reference}/attachments` | List the files visible to the person who complained. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |
| `POST /api/public/complaints/{reference}/attachments` | Upload evidence as the person who complained. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |
| `GET /api/public/complaints/{reference}/attachments/{attachmentId}` | Download a visible file. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |
| `DELETE /api/public/complaints/{reference}/attachments/{attachmentId}` | Delete a file you uploaded. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |

## Complaint activity

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/activity` | The staff history of one complaint. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |

## Complaint deadlines

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/organizations/{organizationId}/complaints/{complaintId}/sla` | A complaint's service deadlines. | Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint. |  |

## Public timeline

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/public/complaints/{reference}/timeline` | The public history of one complaint. | The signed-in account that submitted the complaint, or anyone holding its private tracking credential. | public-intake |

## Platform administration

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/admin/accounts` | Search accounts by name or email. | Platform administrator. | search |
| `GET /api/admin/accounts/{id}` | One account and the organizations it belongs to. | Platform administrator. |  |
| `POST /api/admin/accounts/{id}/suspend` | Suspend an account. Every session ends at once. | Platform administrator. A reason is required. |  |
| `POST /api/admin/accounts/{id}/restore` | Restore a suspended account. | Platform administrator. A reason is required. |  |
| `POST /api/admin/accounts/{id}/unlock` | Lift a lock caused by wrong sign-in attempts. | Platform administrator. A reason is required. |  |
| `POST /api/admin/accounts/{id}/password-reset` | Email the account holder a password code. The administrator never sees it. | Platform administrator. A reason is required. | admin-email |
| `GET /api/admin/organizations` | Search organizations by name or address. | Platform administrator. | search |
| `GET /api/admin/organizations/{id}` | One organization and its owners. | Platform administrator. |  |
| `GET /api/admin/organizations/{id}/restore-preview` | How much the next cleanup would delete if the organization were restored now. | Platform administrator. Counts only. |  |
| `POST /api/admin/organizations/{id}/suspend` | Suspend an organization. | Platform administrator. A reason is required. |  |
| `POST /api/admin/organizations/{id}/restore` | Restore a suspended organization. | Platform administrator. A reason is required. |  |
| `GET /api/admin/admins` | The platform administrators. | Platform administrator. |  |
| `POST /api/admin/admins` | Add a platform administrator with a separate account. | Platform administrator. A reason is required. | admin-email |
| `POST /api/admin/admins/{id}/remove` | Remove a platform administrator. The last active one cannot be removed. | Platform administrator. A reason is required. |  |
| `GET /api/admin/audit` | The account audit trail: who did what, when and why. | Platform administrator. |  |
| `GET /api/admin/health` | Database, email delivery and background job status. | Platform administrator. |  |

## Browser error reports

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `POST /api/client-errors` | Report an error from the web application. Only a log entry is kept. | Anyone, signed in or not. | client-errors |

## Health

| Method and path | What it does | Who may call it | Limit |
| --- | --- | --- | --- |
| `GET /api/health` | Whether the service is healthy. | Anyone, signed in or not. |  |
| `GET /api/health/database` | Whether the database answers. | Anyone, signed in or not. |  |
