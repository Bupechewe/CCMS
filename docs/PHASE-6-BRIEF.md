# Phase 6 brief: Notifications

Read this whole file first. Then read `docs/IMPLEMENTATION-PLAN.md` (the Phase 6 section and decisions D5, D13 and D21), `docs/HOSTING-SETTINGS.md`, and the existing notification code (`Application/Services/Notifications`, `InAppNotificationController`, `NotificationPreferenceController`, `NotificationsPage.tsx`, `useUnreadCount.ts`).

## Project

CCMS is a multi-tenant complaint management system.

- Backend: .NET 11, EF Core 11, SQL Server Express. Folder `Main/Backend`, with Api, Application, Domain and Infrastructure projects plus `ComplaintManagement.Tests`.
- Frontend: React 19, Vite, TypeScript, Tailwind 4. Folder `Main/Frontend`.
- Phases 0 to 5 are done and merged. Controllers are thin and call Application services that return a result type. Errors use one shape with an `errorReference`. Retried creates use an `Idempotency-Key`.

## Rules

- Do not run any git command that changes anything. The owner makes every commit, push and pull request. Reading commands such as `git status` and `git diff` are fine.
- Never add attribution lines (Co-Authored-By, session links) to anything.
- Use the latest stable package versions that work together. Check each package before adding it.
- No purple anywhere in the interface. No coloured left-edge strips. Light theme only. Reuse the shared components in `Main/Frontend/src/components/ui` (Skeleton, EmptyState, toasts, Button busy states, ErrorReference).
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Never log or send secrets, tokens, passwords, internal notes or personal data that the recipient should not see. Never put a tracking credential in an email, a log line or a notification.
- Move one feature at a time. Run the backend tests after each feature and fix failures before starting the next.
- If a choice is genuinely the owner's (a provider, a retention period, wording that changes meaning), do not guess. Pick the safest configurable default, record it under "Decisions for the owner" in your final report, and carry on.
- Do not edit the Docs artifact. You may edit `docs/IMPLEMENTATION-PLAN.md` only to tick a Phase 6 checklist item once it is truly done and tested.

## Scope

Do these items, in this order. Two people see the same complaint very differently, so each item must name who receives what.

1. **Audit what exists.** Find out which events already create in-app notifications, who receives them, and what the preferences control. Report a short table of event, recipient, channel before changing anything. Keep existing behaviour that is correct.
2. **Recipients and events.**
   - A registered complainant who is not an organization member gets updates about their own complaints. Delivery is by email and in an account-level inbox that works outside any organization.
   - A public reply from staff notifies the registered complainant. Internal notes never reach the complainant, in any channel, in any payload, in any email.
   - A complainant reply notifies the assigned handler. If the complaint is unassigned, it notifies the organization's administrators (owner and admin roles) instead.
   - Anonymous complainants have no account. They get no notifications, and nothing is ever sent to an address for them.
   - Never notify the person who caused the event, and never notify someone who lost access (a deactivated member, a removed handler).
3. **Opening notifications.** A complainant notification opens the tracking page for that complaint. A staff notification opens the complaint page. Check access on opening. A notification that points somewhere the person can no longer see must say so plainly, not leak the title.
4. **Plain language.** Every notification shows a plain-language event name ("New reply from the complainant"), the complaint title, and the shortened reference with the existing `shortReference` helper. Show an unread count in the header bell and on the notifications page. Opening a notification marks it read. Add "mark all as read".
5. **Email delivery.**
   - Add an email sender behind an interface, configured by SMTP settings (host, port, security mode, user, password, from address, from name) read from configuration and user secrets, never committed.
   - Send from a background queue with retries and a capped retry count, so a request never waits for or fails because of email. A failed send is logged as a warning without the message body.
   - Respect each person's notification preferences. Include the plain-language event, complaint title, shortened reference and a link. No complaint description, no message text, no attachments.
   - For local testing, run Mailpit (an SMTP test inbox with a web page). Add a short section to `docs/` that explains how to start it, what to set, and where to read test emails. Add an opt-in test that sends to Mailpit and is skipped when it is not running.
   - Use a fake sender in the automated tests.
6. **Live updates (D5).** Add SignalR for unread counts, the queue and the open complaint.
   - Authenticate the connection with the existing access token. Authorize every group join on the server (a person joins only groups for organizations and complaints they can view, and for their own inbox).
   - Messages carry no complaint content, only a signal such as "unread count changed" or "complaint X changed". The client then refetches through the normal API so existing access checks apply.
   - The frontend reconnects by itself, falls back to a slow refetch when disconnected, and does nothing visible when it cannot connect.
   - Handle token expiry on a live connection: disconnect when the session ends.
   - Make sure Phase 5 protections still apply (security headers, content security policy allowing the WebSocket origin, correlation IDs, rate limits where sensible).

## Tests

The gate is that tests show each event reaches only the intended people. Add tests for each of these, and keep all existing tests passing:

- Each event and its exact recipients, including the unassigned case and the registered, anonymous and member complainant cases.
- Internal notes never produce a complainant notification or email.
- A person from another organization never receives or reads another organization's notification (cross-tenant).
- The actor is never notified. A deactivated member is never notified.
- Preferences switch email and in-app delivery off independently.
- Email content contains no description, message text or tracking credential.
- Unread count, mark one read, mark all read.
- SignalR: connection needs a valid token, joining an unauthorized group is refused, signals carry no content, and a revoked or expired session is disconnected.
- Frontend unit tests for the bell, unread count and reconnect fallback, and a Playwright test for a handler seeing a complainant reply arrive and the unread count change.

Commands:

- Backend, from `Main/Backend`:
  ```powershell
  $env:CCMS_TEST_SQLSERVER = ".\SQLEXPRESS"
  dotnet restore
  dotnet build -c Release --no-restore
  dotnet test -c Release --no-build
  ```
- Frontend, from `Main/Frontend` (run one command at a time):
  ```powershell
  npm run lint
  npm run build
  npm run test
  npx playwright test
  ```
- Tests that assert dates use the Africa/Lusaka reporting zone (UTC+2). Do not use the UTC date for "today".
- Add any needed EF migration, review it, and tell the owner to run `dotnet ef database update --project ComplaintManagement.Infrastructure --startup-project ComplaintManagement.Api` from `Main/Backend`.

## Stop state

Stop when everything builds and every test passes, with all changes left uncommitted in the working tree. Do not start Phase 7.

## Final report

Finish with a short report in this order:

1. The event, recipient and channel table (what you found, then what it is now).
2. What changed, per item, in one or two lines each.
3. Migrations added, and what each does.
4. Test results (counts) for backend, frontend unit and Playwright. Say what you could not verify (for example real email delivery).
5. Anything you left out or changed from this brief, and why.
6. Decisions for the owner.
7. Files the owner should look at first.
