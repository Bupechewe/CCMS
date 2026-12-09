# Complaint Management API integration tests

These tests run the API against a real SQL Server: a SQL Server 2022 container, or the server named in `CCMS_TEST_SQLSERVER`.

## Run

From `Main/Backend`:

```bash
dotnet test ComplaintManagement.Tests
```

## Test isolation

- One SQL Server (a Testcontainer, or the server named in `CCMS_TEST_SQLSERVER`) is shared by all test classes through the `SqlServer` collection fixture.
- Every test receives a uniquely named database.
- The test host explicitly replaces the application's `ComplaintDbContext` registration so it cannot silently connect to the developer's configured database.
- Test users and organization slugs are unique per fixture as an additional safeguard.
- Test JWT validation is explicitly configured to match the issuer, audience, and signing key used by the test token generator.

## Layout

| File | Contents |
|---|---|
| `SqlServerFixture.cs` | The shared SQL Server and its safe database cleanup |
| `IntegrationTestBase.cs` | Per-test database, application host, tokens and helpers used by every integration test class |
| `TenantIsolationTests.cs` | Cross-tenant and inactive-account access |
| `OrganizationTests.cs`, `InvitationTests.cs`, `MembershipAndOwnershipTests.cs` | Organizations, invitations, roles and ownership |
| `IntakeTests.cs`, `ComplaintLifecycleTests.cs`, `CommunicationAndActivityTests.cs`, `AttachmentTests.cs` | Complaints from submission to closure |
| `CategoryAndClassificationTests.cs`, `SlaTests.cs`, `NotificationTests.cs`, `ReportingTests.cs`, `AuditLogTests.cs` | Configuration, deadlines, notifications, reports and audit |
| `AccountRecoveryTests.cs`, `ProductionHardeningTests.cs` | Sign-up, password reset, CORS and error handling |
| `Attachments/`, `Security/`, `ImageMetadataRemoverTests.cs` | Tests that need no database |

New integration tests go in the file for their topic and derive from `IntegrationTestBase` with `[Collection(SqlServerCollection.Name)]`.

## Coverage

### Tenant isolation and complaint access

1. A member can list complaints in their own organization without seeing another tenant's complaints.
2. A non-member cannot list another organization's complaints.
3. A member cannot read another tenant's complaint by changing the complaint ID.
4. A non-member cannot create a complaint in another organization, and no row is inserted.
5. A member cannot update another tenant's complaint, and the other tenant's row remains unchanged.
6. A basic Member cannot change complaint status.
7. An inactive membership is denied.
8. An inactive organization is denied.
9. A deactivated user cannot use an old access token.
10. An anonymous request is denied.

### Organization onboarding

11. An authenticated user can create an organization and automatically becomes its Owner.
12. A user can create multiple organizations and own each independently.
13. A duplicate slug returns HTTP 409 Conflict.
14. Invalid slug syntax is rejected.
15. Anonymous organization creation is denied.
16. A deactivated user cannot create an organization.

The test suite is not a substitute for a full security review, and a passing suite does not establish production readiness.


## Organization management coverage

The integration suite also verifies that authenticated users can list only their active organization memberships and retrieve organization details only when they have an active membership. It covers inactive memberships, deactivated users, and cross-tenant organization-ID access.


### Guest complaint access

- Guest intake returns a separate 256-bit random access token once; only its SHA-256 hash is stored.
- The public complaint reference alone cannot retrieve complaint details.
- Valid access requires `X-Guest-Access-Token`; the response excludes guest contact details.
- Invalid, expired, and revoked credentials return the same not-found response.
- A guest can revoke their own access, and revocation is written to the organization audit log.


### Complaint attachments

- Owner upload/list/download/delete flow, internal visibility enforcement, soft-delete metadata and audit events.
- Registered complainant-facing reads cannot reveal internal attachments.
- Guest uploads and downloads require the existing guest access token.
- Cross-tenant complaint routes are denied.
- Spoofed file extensions/content signatures are rejected.
- Unit tests cover supported file types, unsafe extensions, path stripping and signature mismatch.
- Database-level composite foreign key rejects attachment rows whose organization does not match the referenced complaint.
- Per-complaint retained-storage quotas are enforced under a serialized complaint-row lock.
