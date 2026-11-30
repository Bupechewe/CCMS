# ADR-001: Organization roles and permissions

- **Status:** Accepted as the initial backend authorization baseline
- **Scope:** Organization-level authorization; platform administration is separate

## Context

The SRS identifies Platform Administrator, Organization Administrator, Complaint Handler, and Complainant. The current database also contains `Owner` and legacy role strings (`Member`, `Admin`, `Manager`, `Agent`). Authorization must be consistent and fail closed while existing records remain compatible.

## Decision

1. Canonical organization roles are `Owner`, `OrganizationAdministrator`, `ComplaintHandler`, and `Complainant`.
2. `Owner` and `OrganizationAdministrator` receive organization-administration permissions. Ownership itself is protected and cannot be granted through ordinary role assignment.
3. `ComplaintHandler` receives assigned-case operational permissions. A role permission does not itself authorize access to every complaint; resource/department assignment checks remain mandatory.
4. `Complainant` can submit, track, and communicate about their own complaints only.
5. Legacy `Admin`, `Manager`, and `Agent` values are normalized to the corresponding canonical roles. Legacy `Member` remains read-only until membership data is migrated deliberately.
6. Unknown or blank role values are denied by default.
7. Platform Administrator is not an organization membership role. Platform-wide operations require a separate platform authorization model and must not imply automatic access to complaint contents.

## Consequences

- All new authorization checks must use the central permission matrix rather than ad hoc string comparisons.
- Endpoints that list or retrieve complaints must add resource-level filtering before the handler and complainant roles are enabled for those endpoints.
- Role changes and ownership transfers must be audited and protected against removing or demoting the final active owner.
- Legacy role data requires a controlled migration plan; this decision does not silently rewrite existing membership rows.
