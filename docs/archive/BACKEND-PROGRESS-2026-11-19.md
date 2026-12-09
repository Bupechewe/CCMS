# CCMS Backend Progress Tracker

**Baseline:** Backend Completion Baseline v1.0  
**Target:** 24 November 2026  
**Last updated:** 19 November 2026

## Status key

- `NOT STARTED`: no implementation evidence yet
- `IN PROGRESS`: partial implementation; acceptance criteria remain
- `BLOCKED`: dependency or decision prevents progress
- `COMPLETE`: all module acceptance criteria and tests have passed

## Module register

| ID | Module | Status | Evidence / remaining work |
|---|---|---|---|
| BE-01 | Identity and authentication | IN PROGRESS | Registration, email confirmation and login exist. Complete revocation, password recovery, session lifecycle and security verification. |
| BE-02 | Organizations and tenancy | IN PROGRESS | Organization create/list/detail and tenant checks exist. Complete settings lifecycle and centralized tenant access enforcement. |
| BE-03 | Membership and authorization | IN PROGRESS | Canonical role/permission matrix, invitation lifecycle and member administration endpoints are implemented in source. Role delegation is enforced; self-removal and Owner-role mutation are blocked; ownership transfer is explicit and transactional. The new membership API tests await local verification. Broader resource-level authorization remains. |
| BE-04 | Complaint intake | IN PROGRESS | Basic authenticated complaint creation exists. Complete reference generation, guest submission policy and secure guest tracking. |
| BE-05 | Complaint lifecycle | IN PROGRESS | Basic list/read/status operations exist. Assignment, filtering, pagination, resolution and full lifecycle history remain. |
| BE-06 | Workflow engine | IN PROGRESS | Basic definitions, states and transitions exist. Draft/published versions, validation and immutable version behavior remain. |
| BE-07 | Communication | COMPLETE | v13 passed the API build, 82/82 automated tests, clean 12-migration SQL Server deployment and model-snapshot check on 19 November 2026. |
| BE-08 | Attachments | IN PROGRESS | v14 implementation prepared: private local storage adapter, file allowlist/signature checks, public/internal visibility, tenant/resource authorization, soft deletion, audit records and 30-day purge worker. Awaiting local build, integration tests and clean migration verification. |
| BE-09 | Audit and history | IN PROGRESS | Organization-scoped audit event foundation now records invitation and membership events. Complete audit access, broader mutation coverage and complaint lifecycle history. |
| BE-10 | Organization configuration | NOT STARTED | Departments, categories, priorities and portal settings. |
| BE-11 | Notifications | IN PROGRESS | Email verification exists. Event-driven complaint notifications, durable retries and delivery tracking remain. |
| BE-12 | SLAs and escalation | NOT STARTED | Response/resolution targets, overdue detection and escalation. |
| BE-13 | Analytics and reporting | NOT STARTED | Defined metrics, tenant-safe queries and reconciliation tests. |
| BE-14 | Integration and API access | NOT STARTED | API credentials, documented integration contracts and webhooks. |
| BE-15 | Platform administration | NOT STARTED | Separate platform-level authorization and administrative operations. |
| BE-16 | Reliability and operations | IN PROGRESS | Basic health checks and structured application setup exist. Background processing, operational controls, backup/recovery and deployment readiness remain. |
| BE-17 | Testing and quality | IN PROGRESS | The user locally verified v5 with 46/46 tests and v6 with 56/56 tests passing on 19 November 2026. Eight complaint-intake integration tests have been added in v7 and await local verification. Migration-chain and broader acceptance testing remain. |
| BE-18 | Deployment readiness | NOT STARTED | Clean migration-based setup, production configuration, secrets, HTTPS, documentation and deployment rehearsal. |

## Latest implementation increment

**Role and permission foundation**

- Added canonical organization roles: Owner, OrganizationAdministrator, ComplaintHandler and Complainant.
- Added a central permission matrix with default-deny behavior.
- Added compatibility normalization for existing Admin, Manager and Agent role strings.
- Kept legacy Member read-only pending a deliberate data migration.
- Prevented ordinary membership role assignment from granting Owner.
- Updated complaint status-transition authorization to use the central permission matrix.
- Added unit tests for the role matrix and ownership-assignment guard.

**Verification status:** the user reported a successful local build and 31/31 tests passing for this increment on 18 November 2026. The source-preparation environment did not have the .NET SDK installed.

## Verified BE-03 increment: invitation lifecycle and role foundation

- Added organization invitation persistence with normalized email, intended role, inviter, expiry, acceptance/revocation timestamps and SHA-256 token hash.
- Added invitation creation, pending-list, revocation and acceptance endpoints.
- Invitation tokens are generated from 32 cryptographically random bytes; only the hash is stored. The email link carries the token in the URL fragment so it is not sent in the HTTP request URL.
- Acceptance requires an authenticated, active, email-confirmed user whose normalized email matches the invitation.
- Acceptance uses a ReadCommitted transaction and a conditional database update as the single-use concurrency gate. The user verified the concurrent-acceptance test passes.
- Added organization-scoped audit events for invitation creation, delivery failure, revocation, membership creation and reactivation.
- Normal invitations cannot grant Owner or legacy Member. Only Owner/OrganizationAdministrator membership roles have the membership-management permission. Only Owner may invite an OrganizationAdministrator; an OrganizationAdministrator may invite ComplaintHandlers and Complainants.
- Invitations expire after seven days. Pending duplicate invitations are rejected. SMTP delivery failure invalidates the persisted invitation.
- Added migration `20261118223000_AddOrganizationInvitationsAndAudit`.
- Added ten invitation integration tests covering token hashing, owner-only membership management, Owner-role rejection, email matching, successful one-time acceptance, revocation, expiry, unverified accounts, duplicate pending invitations and concurrent acceptance.
- Added two unit tests for role delegation rules. The user verified v4 with 43/43 tests passing and reported that the test project build completed successfully with no warnings in a separate build.
- Added a capturing email test double so the tests can extract the token from the email link without exposing it in API responses.

**Verification status:** user-reported local verification of v5 on 19 November 2026: 46/46 tests passed, zero failures, zero skipped, 246.4 seconds. BE-03 remains `IN PROGRESS`.

## Verified BE-03 increment: API-level invitation authorization tests

Added three integration tests against the real invitation endpoint:

- OrganizationAdministrator can invite a ComplaintHandler.
- OrganizationAdministrator cannot invite another OrganizationAdministrator; the request is forbidden and no invitation is persisted.
- Owner can invite an OrganizationAdministrator.

These tests exercise endpoint wiring, membership lookup, permission checks, persistence and email delivery behavior rather than only testing the permission helper. The user subsequently verified the v5 package locally: 46/46 tests passed, zero failures, zero skipped, in 246.4 seconds.


## Current BE-03 increment: membership administration (v6; awaiting local verification)

Added organization-scoped endpoints:

- `GET /api/organizations/{organizationId}/members` lists active and inactive membership records for Owner/Administrator actors only.
- `PATCH /api/organizations/{organizationId}/members/{membershipId}/role` changes a member role while enforcing the central role-delegation policy. Owner cannot be assigned through this endpoint; self-role changes are rejected.
- `DELETE /api/organizations/{organizationId}/members/{membershipId}` deactivates a membership without deleting its history. Self-deactivation and Owner deactivation are blocked.
- `POST /api/organizations/{organizationId}/members/{membershipId}/reactivate` restores an inactive membership only when its account is active and email-confirmed.
- `POST /api/organizations/{organizationId}/ownership/transfer` transfers ownership explicitly. The previous Owner becomes OrganizationAdministrator; the successor becomes Owner. Any pre-existing additional active Owners are normalized to Administrator in the same transaction.

Mutations use a serializable transaction and SQL Server `UPDLOCK, HOLDLOCK` on the organization row to serialize organization membership administration. All target membership lookups include the organization ID, preventing cross-tenant membership-ID manipulation. Mutations append organization audit events.

Ten API integration tests cover member-list tenant isolation, role change and audit, Administrator promotion denial, deactivation/reactivation, Owner/self-deactivation and self-demotion denial, ownership transfer, Administrator transfer denial and cross-tenant target rejection.

**Verification status:** source package prepared from the user-verified v5 baseline. The source-preparation environment has no .NET SDK, so v6 has not been built or tested here. Expected test count is 56 if all 46 existing tests remain unchanged. User verification is required before treating these endpoints as accepted.

## Remaining BE-03 tasks

1. Verify v6 membership-administration endpoints and tests locally; fix any failures before continuing.
2. Add concurrency tests for simultaneous ownership transfer and membership deactivation/role changes.
3. Extend invitation tenant-isolation and audit-event assertions where useful.
4. Verify the migration and updated EF model snapshot against a clean SQL Server database; migrate integration tests from EnsureCreatedAsync to applying the migration chain.
5. Review transaction behavior and concurrency under parallel invitation creation.
6. Complete resource-level authorization and audit coverage for every membership mutation.


## Acceptance rule

A module is not `COMPLETE` until its defined acceptance criteria and relevant automated tests pass. A source change or successful compilation alone is not completion evidence.


## Current BE-04 increment: configurable registered and guest intake (v7; awaiting local verification)

- Added organization settings `AllowRegisteredSubmissions` (default `true`, preserving existing behavior) and `AllowGuestSubmissions` (default `false`, explicit opt-in).
- Added Owner/Administrator-only GET and PUT endpoints for the organization complaint-submission settings. Updates append an organization audit event.
- Added anonymous public portal intake at `POST /api/public/organizations/{slug}/complaints`. A confirmed, active registered account may submit without becoming an organization member when registered intake is enabled. An anonymous guest may submit only when guest intake is enabled and must provide a valid name and email.
- Kept the existing member-only `POST /api/organizations/{organizationId}/complaints` route and made it honor the registered-submission setting; this preserves the stricter internal route rather than weakening its membership checks.
- Added 128-bit cryptographically random `CMP-` public references. The database enforces uniqueness with a filtered unique index; legacy complaint rows may retain null references. The public response does not disclose the sequential complaint ID.
- Added a per-IP public intake rate limit of 20 requests per minute. This is a basic abuse-control layer, not a substitute for CAPTCHA, reputation controls or a durable anti-spam pipeline.
- Added migration `20261119123000_AddComplaintIntakeSettingsAndReferences` and updated the EF model snapshot.
- Added eight API integration tests for settings authorization/audit, default guest denial, successful guest submission and opaque reference uniqueness, invalid guest contact data, registered non-member portal submission, disabled registered intake across both routes, and inactive-organization rejection. Expected suite total: 64 tests.

**Verification status:** package prepared from user-verified v6 (56/56 tests). This environment has no .NET SDK, so v7 has not been built or tested here. User verification is required.

### BE-04 remaining work

1. Verify v7 build, all 64 tests, and apply the migration chain against a clean SQL Server database.
2. Implement secure guest complaint tracking with a separate high-entropy access credential or verified email challenge; never allow tracking by public reference alone.
3. Add notification delivery for guest and registered submissions through a durable outbox, with retry and failure tracking.
4. Add stronger abuse controls (CAPTCHA/honeypot, per-organization limits, duplicate detection and monitoring) and privacy/retention policy for guest contact data.
5. Add intake audit/history records and configurable form fields/categories once the organization-configuration module is implemented.


## 2026-11-19 — BE-04 guest access increment (v9)

Implemented a separate guest complaint access credential: 256-bit CSPRNG token, Base64URL transport, SHA-256 hash at rest, 30-day expiry, token supplied in `X-Guest-Access-Token`, generic 404 for invalid/expired/revoked credentials, and guest-initiated revocation. Guest tracking returns only complaint reference, subject, status, and timestamps; it does not return guest contact details. Revocation emits an organization audit event. A unique token-hash index and one-access-record-per-complaint constraint are included in migration `20261119140000_AddComplaintGuestAccess`.

Added integration coverage for token hash persistence, reference-only denial, valid tracking, invalid token denial, expiry, and revocation. These tests have not yet been run in this packaging environment. The integration test harness currently uses `EnsureCreatedAsync`; the migration chain still requires a separate clean-database migration verification.


## 2026-11-19 — BE-05 complaint assignment and resource visibility (v11; awaiting local verification)

Implemented the first complaint-lifecycle increment on top of the user-verified v10 baseline:

- Added organization-scoped assignment and reassignment to active, email-confirmed `ComplaintHandler` members only. Owner and OrganizationAdministrator actors are authorized through the existing `ManageAssignments` permission; handlers and complainants cannot assign work.
- Added explicit unassignment support. Repeating the current assignment is rejected as a conflict rather than creating meaningless history entries.
- Added append-only `ComplaintAssignmentHistory` records containing previous assignee, new assignee, actor, optional reason and timestamp. Assignment updates and history insertion occur in one serializable transaction with a SQL Server row lock on the complaint.
- Added assignment-history retrieval, scoped to users who may view the corresponding complaint.
- Corrected complaint list/detail authorization: Owner/Administrator and legacy roles with organization-wide view permission can see tenant complaints; handlers see only complaints assigned to them; complainants see only complaints they submitted. Other roles are denied.
- Restricted complaint status transitions for ComplaintHandlers to complaints currently assigned to them, closing an object-level authorization gap.
- Added migration `20261119150000_AddComplaintAssignment` and updated the EF model snapshot.
- Added five integration tests for assignment/unassignment history, handler visibility, handler transition scoping, assignment permission denial and rejection of ineligible/cross-tenant assignees. Expected suite total: 74 tests.

**Verification status:** source package prepared from v10, which the user verified with a successful API build, 69/69 integration tests and a clean nine-migration SQL Server deployment. This environment has no .NET SDK, so v11 has not been built or tested here. User verification is required before acceptance. The new migration must also be applied to a separate clean SQL Server database.

### BE-05 remaining work

1. Verify v11 build, all 74 tests and the new migration on a clean database.
2. Add priority management and validated priority configuration.
3. Add robust complaint search, filters, sorting and bounded pagination.
4. Add explicit resolution/closure metadata and reopen behavior integrated with configured workflow transitions.
5. Add complaint lifecycle event history for status transitions and other important changes.
6. Review resource-level authorization across every complaint endpoint, including communication and attachment endpoints as they are introduced.


## Increment v12 — Complaint priority and lifecycle management (implementation prepared; awaiting local verification)

- Added controlled complaint priorities: Low, Normal, High, Urgent.
- Added priority change history with actor, reason, timestamp, tenant scope, and transaction locking.
- Added explicit workflow-state lifecycle metadata: Active, Resolved, Closed. Owners/administrators may configure a state's lifecycle stage only before complaints use it.
- Enhanced workflow transitions to record append-only lifecycle history and actor, reason, resolution summary, and timestamps.
- Resolution requires a summary; closure requires a prior Resolved stage; reopening requires an allowed workflow transition to Active and a reason.
- Reopening clears current resolution/closure fields but preserves prior events and resolution summaries in lifecycle history.
- Added priority and lifecycle history read endpoints, with existing complaint visibility rules applied.
- Added integration tests for priority changes, invalid priority, and resolve/close/reopen flow.
- Migration: `20261119170000_AddComplaintLifecycleManagement`.
- **Not accepted until** the user reports a successful API build, full test run, and clean SQL Server migration verification.


## Increment v13 — Complaint communication (accepted 19 November 2026)

- Added append-only `ComplaintMessages` persistence with organization and complaint scope, optional registered author, guest display name, message type, body and UTC timestamp.
- Added database foreign keys, a supported-message-type check constraint, bounded body length and indexes for tenant and chronological complaint retrieval.
- Added staff message history and creation endpoints. Owners/administrators may communicate on organization complaints; ComplaintHandlers may communicate only on currently assigned complaints. Every request rechecks active membership, active organization/account and confirmed email.
- Added `PublicReply`, `InternalNote` and `ComplainantResponse` message types. Complainants cannot create internal notes or impersonate staff.
- Added complainant-facing message history and response endpoints for the original registered submitter or a guest presenting the existing high-entropy guest token in `X-Guest-Access-Token`. Public references remain locators, not credentials.
- Internal notes are excluded in the complainant-facing database query, including for guest access. Staff message history returns internal notes only after staff complaint visibility checks.
- Added deterministic ordering by timestamp and identity, and updates the complaint `UpdatedAt` timestamp when a message is added.
- Added migration `20261119190000_AddComplaintCommunication`, including message-type and byte-length database constraints, updated the EF model snapshot, and documented the endpoints in `COMPLAINT-COMMUNICATION-API.md`.
- Added four integration tests for internal-note confidentiality, complainant response restrictions, guest message exchange and tenant isolation.

**Verification status:** user-reported API build passed; all 82 tests passed (0 failed, 0 skipped); all 12 migrations applied to a fresh SQL Server database; `has-pending-model-changes` reported no changes. v13 is accepted. The packaging environment has no .NET SDK, so subsequent increments still require local compilation and execution.


## Increment v14 — Complaint attachments (implementation prepared; awaiting local verification)

- Added `ComplaintAttachments` metadata persistence and migration `20261119200000_AddComplaintAttachments`, with tenant/complaint/user foreign keys, a composite tenant/complaint foreign key, visibility and size check constraints, chronological indexes and a filtered unique storage-key index.
- Carried forward the locally verified v13 migration identifier `20261119190000_AddComplaintCommunication` and its message-body byte-length check constraint.
- Added private filesystem storage behind `IAttachmentStorage`; generated 256-bit random storage keys; files are stored outside `wwwroot`, never under user-controlled paths, and are not served as static content.
- Added a 10 MiB per-file limit, 20-file/50 MiB retained-per-complaint quotas with serialized quota checks, server-side extension allowlist (PDF/PNG/JPEG/TXT), content-signature checks, safe file-name handling, server-selected media types and streaming SHA-256 calculation.
- Added organization staff and complainant-facing upload/list/download/delete endpoints. Owners/administrators can manage organization complaints; handlers are restricted to currently assigned complaints; complainants can see public files and manage their own uploads. Guest access uses the existing `X-Guest-Access-Token`; public references alone do not authorize access.
- Added `Public`/`Internal` visibility. Internal attachments are excluded from complainant-facing queries and downloads. Public uploads cannot select internal visibility.
- Deletion is soft-delete with actor, timestamp and reason, complaint `UpdatedAt` update and organization audit event. A hosted worker purges bytes after the configured 30-day retention period while preserving metadata.
- Added attachment API documentation and integration/unit tests for visibility, guest access, tenant isolation, deletion and file-signature policy.

**Verification status:** not yet accepted. This packaging environment has no .NET SDK. The user must run the API build, full SQL Server-backed test suite and apply all 13 migrations to a new disposable database before v14 can be accepted. Local filesystem storage is single-instance; malware scanning and production encrypted-volume provisioning remain deployment controls.
