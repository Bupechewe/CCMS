# Complaint Lifecycle API

All endpoints require a bearer access token and an active organization membership. Complaint reads and mutations are tenant-scoped. Complaint handlers may only work on complaints assigned to them; owners and organization administrators have organization-wide access. Nobody can use these staff routes on a complaint they submitted themselves; they follow it through their personal complaint routes.

## Assignment

`PATCH /api/organizations/{organizationId}/complaints/{complaintId}/assignment`

```json
{ "assignedToUserId": 42, "reason": "Billing queue" }
```

Owners and organization administrators only. The assignee must be an active, email-confirmed complaint handler of the organization; `null` unassigns. `GET .../assignment-history` lists the changes.

When a member is removed from the organization, their open complaints are unassigned in the same transaction, each change is recorded, and the owners and administrators are notified. A reopened complaint whose previous assignee is no longer an active member is also left unassigned.

## Priority

`PATCH /api/organizations/{organizationId}/complaints/{complaintId}/priority`

Request:

```json
{ "priority": "High", "reason": "Customer impact increased" }
```

Allowed priorities are `Low`, `Normal`, `High`, and `Urgent` (case-insensitive). Owners, organization administrators, and complaint handlers may change priority. Handlers are restricted to complaints assigned to them. Every change is transactionally recorded in priority history.

Organizations may relabel or disable priorities (`/priority-options`); a disabled priority is refused. `GET /api/organizations/{organizationId}/complaints/{complaintId}/priority-history` returns append-only priority changes visible to the caller.

## Workflow lifecycle semantics

Each workflow state has a lifecycle stage: `Active`, `Resolved`, or `Closed`. An owner or organization administrator configures this metadata with:

`PATCH /api/organizations/{organizationId}/workflows/states/{stateId}/lifecycle-stage`

```json
{ "lifecycleStage": "Resolved" }
```

A state's lifecycle stage cannot be changed after any complaint has entered that state. This prevents existing records from being reinterpreted retroactively. The workflow transition graph remains authoritative: a lifecycle operation is rejected unless the configured transition from the current state to the requested state exists.

## Transition, resolution, closure and reopening

`PATCH /api/organizations/{organizationId}/complaints/{complaintId}/status`

The body names the target state with `targetStateId`, or with `status` (the state's code or name). `reason` and `resolutionSummary` are used as shown below.

Normal workflow transition:

```json
{ "status": "IN_PROGRESS", "reason": "Investigation started" }
```

Resolution requires a non-empty resolution summary:

```json
{ "status": "RESOLVED", "resolutionSummary": "Replaced the failed component." }
```

Closing is permitted only from a `Resolved` lifecycle stage and only where the workflow has an allowed transition to the target `Closed` state:

```json
{ "status": "CLOSED" }
```

Reopening a resolved or closed complaint requires a configured transition to an `Active` state and a reason:

```json
{ "status": "IN_PROGRESS", "reason": "The reported issue returned." }
```

Resolution and closure timestamps and actors are stored on the complaint. Reopening clears the current resolution/closure fields while preserving the full prior lifecycle event and resolution summary in history. The latest reopen timestamp and actor remain on the complaint. Lifecycle changes use a serializable transaction and a SQL Server update lock to prevent concurrent state changes from racing.

`GET /api/organizations/{organizationId}/complaints/{complaintId}/lifecycle-history` returns the append-only state transition, resolution, closure, and reopening history.

## Response visibility

Complaint list and detail responses include priority, workflow state, lifecycle stage, resolution metadata, closure metadata, and latest reopening metadata. Handlers see only assigned complaints; owners and organization administrators see all complaints in the organization except their own submissions. Complainants use `/api/me/complaints` and the public tracking routes. Workflows are published with `POST /api/organizations/{organizationId}/workflows/publish`.
