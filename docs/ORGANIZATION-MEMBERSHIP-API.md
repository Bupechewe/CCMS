# Organization Membership Administration API

All routes require a valid authenticated user token. The actor account must be active and email-confirmed for membership administration. Every route is scoped by `organizationId`; a membership ID from another organization is treated as not found.

## List members

`GET /api/organizations/{organizationId}/members`

Owner and OrganizationAdministrator only. Returns membership ID, user ID, name, email, role, active state and join timestamp. Includes inactive memberships for administrative review. `GET .../members/{membershipId}` returns one member.

## Change a member role

`PATCH /api/organizations/{organizationId}/members/{membershipId}/role`

Request body:

```json
{ "role": "ComplaintHandler" }
```

Only roles recognized by the canonical role model can be assigned. Owner cannot be assigned through this route. Only an Owner can grant OrganizationAdministrator. An actor cannot change their own role. Inactive memberships must be reactivated first. Successful changes append `MembershipRoleChanged` to the organization audit log.

## Deactivate a membership

`DELETE /api/organizations/{organizationId}/members/{membershipId}`

Deactivates access without deleting the membership or its audit history. An actor cannot deactivate themselves or an Owner. The actor must have permission to manage the target role. Successful changes append `MembershipDeactivated` and answer 204.

Open complaints assigned to that person are unassigned in the same transaction. Each one is recorded in its assignment history and in the organization audit log (`ComplaintUnassigned`), and the owners and administrators are notified. Resolved and closed complaints keep their record of who handled them.

## Reactivate a membership

`POST /api/organizations/{organizationId}/members/{membershipId}/reactivate`

Reactivates an existing membership only if its account is active and email-confirmed. Self-reactivation and Owner-role reactivation are not allowed through this route. Successful changes append `MembershipReactivated`.

## Transfer ownership

`POST /api/organizations/{organizationId}/ownership/transfer`

Request body:

```json
{ "targetMembershipId": 123 }
```

Only the current active Owner may transfer ownership. The target must be another active membership belonging to the same organization, and its user account must be active and email-confirmed. The former Owner becomes OrganizationAdministrator; the successor becomes Owner. Any additional pre-existing active Owner memberships are normalized to OrganizationAdministrator in the same transaction. The operation appends `OrganizationOwnershipTransferred` and any required `OrganizationOwnershipRoleAdjusted` audit events.

## Invitations

| Route | Who |
| --- | --- |
| `POST /api/organizations/{organizationId}/invitations` (`email`, `role`) | Owner or administrator; only the Owner may invite an administrator. Answers 202. |
| `GET /api/organizations/{organizationId}/invitations` | Owner or administrator. |
| `DELETE /api/organizations/{organizationId}/invitations/{invitationId}` | Owner or administrator. |
| `POST /api/public/invitations/preview` (token in the body) | Anyone holding the token. |
| `POST /api/organizations/invitations/accept` | The signed-in account with the invited email address. |

Invitations are single use and expire after seven days. Only a hash of the token is stored; the emailed link carries it in the URL fragment.

## Transaction and concurrency behavior

Role changes, deactivation, reactivation and ownership transfer run in serializable SQL Server transactions and acquire an update/hold lock on the organization row before reading or changing memberships. This serializes administrative mutations within one organization and protects the Owner-role invariant. Invitation acceptance is a separate workflow and cannot grant Owner.

## Authorization response behavior

- `401`: no valid authenticated user identity.
- `403`: actor is inactive/unverified, not an active organization member, lacks membership-management permission, or attempts a forbidden role operation.
- `404`: organization or organization-scoped membership does not exist (including a membership ID belonging to another tenant).
- `409`: state conflict, such as duplicate deactivation/reactivation or an inactive target for role change.
- `400`: invalid request data or unsupported role.
