# CCMS public entry and onboarding

## Existing capabilities and changes

| Workflow | Existing route and behaviour | Public-entry implementation |
| --- | --- | --- |
| Public entry | The root redirected into the protected workspace. | `/` links to account access, organisation creation, invitation review, complaint submission and tracking. Signed-in visitors can open their workspace. |
| Accounts | The `/api/auth` group handled registration, email confirmation, login and password recovery. `GET /api/me` returned authenticated memberships and permissions. | Registration can carry a same-origin destination through email verification. A platform account gains organisation authority only through creation or invitation acceptance. |
| Organisation creation | `POST /api/organizations` created an organisation and its initial Owner membership together. The settings area already provided profile, intake, workflow and membership tools. | Creation accepts optional public profile information and writes an audit event in the same transaction as the organisation and Owner membership. The setup page links to the existing tools and records explicit completion. |
| Invitations | Tenant administrators and Owners created and revoked invitations. The signed-in recipient could accept a single-use invitation. | `POST /api/public/invitations/preview` checks a pending token and returns the organisation name, assigned role and expiry. Authenticated callers also learn whether their account matches the invitation. New invitees verify their invited address and explicitly accept the original role. |
| Complaints | `/public/organizations/:slug` loaded permitted submission methods. Registered accounts and guest or anonymous credentials unlocked their corresponding tracking interfaces. | `/submit-complaint` accepts an organisation address or a same-origin CCMS portal link. The registered submission path can return to the organisation portal after account verification. `/track` leads to credential-based tracking and links to the signed-in complaint list. |

## Resuming and completing setup

Organisation form drafts are stored in the current browser tab under the account ID. When an organisation is created, its Owner is taken to `/settings/setup?organization=<id>`. Following that link after a refresh prompts for sign-in if needed. The organisation ID is resolved against the authenticated membership list.

The setup page remains available from the organisation dashboard. Intake, profile, classification, workflow, team and notification settings can be reviewed individually. The Owner can explicitly mark initial setup complete through `POST /api/organizations/{id}/setup/complete`. Completion is idempotent and tenant-scoped. It records the server timestamp and an audit event under the same organisation lock used for membership administration. Setup completion is a record of the Owner’s review and is separate from the organisation’s public intake settings.

## Invitation continuation

Invitation review takes the token in a request body and responds with `Cache-Control: private, no-store`. Responses contain the assigned role and organisation display name. Recipient email and token values are excluded. A request using the invitation during registration must supply the invited email address. Email verification establishes the account and leaves membership creation to the explicit authenticated acceptance request.

The invitation deep link and verification continuation carry the invitation credential in a URL fragment. The frontend removes it from the address bar, retains it in the current tab for recovery and clears it when accepted or rejected as invalid. After acceptance, the workspace link requests the invited organisation. The account context determines whether it can be opened and which role applies.

## Migration and testing

`AddOrganizationSetupCompletion` adds a nullable timestamp to the organisations table. Existing organisations can review and complete setup later. Its schema rollback drops the completion timestamp.

Playwright covers public entry and mobile accessibility, portal address validation, new and existing account onboarding, setup recovery after refresh and invitation continuation through email verification. SQL Server integration tests cover atomic duplicate organisation creation, Owner-only setup completion, invitation token and email matching, assigned roles and migration rollback.
