# Backend: current state

Phases 1 to 8 of the [implementation plan](IMPLEMENTATION-PLAN.md) are built; Phase 9 is the release checks, whose results are in [RELEASE-RESULTS.md](RELEASE-RESULTS.md). The earlier module-by-module tracker is kept in [the archive](archive/BACKEND-PROGRESS-2026-11-19.md).

| Area | State |
| --- | --- |
| Accounts, sign-in, sessions, recovery, lockout | Built ([accounts](ACCOUNTS-API.md)) |
| Platform administration | Built |
| Organizations, roles, invitations, ownership | Built ([membership](ORGANIZATION-MEMBERSHIP-API.md)) |
| Intake: registered, guest, anonymous | Built ([intake](COMPLAINT-INTAKE-API.md)) |
| Assignment, workflow, priority, resolution | Built ([lifecycle](COMPLAINT-LIFECYCLE-API.md)) |
| Messages and attachments | Built ([communication](COMPLAINT-COMMUNICATION-API.md), [attachments](COMPLAINT-ATTACHMENTS-API.md)) |
| Service deadlines and escalation | Built |
| Notifications and live updates | Built; notification email sending is off until switched on |
| Reports, exports, audit logs | Built ([reports](REPORTS-AND-EXPORTS-API.md)) |
| Legal texts, terms acceptance, account deletion | Built; organizations confirm their own wording |
| Health checks and file logging | Built |
| Backup and restore | Scripts and instructions ([backup and restore](BACKUP-AND-RESTORE.md)); scheduling depends on the server |
| API keys and webhooks for other systems | Not built |
| Malware scanning of uploads | Not built |
| Running more than one server instance | Not supported |
