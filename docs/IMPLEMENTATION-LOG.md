# CCMS implementation log

A record of what was built in each phase of the implementation plan, why, and how it was checked. It continues the style of `ACCESS-IMPLEMENTATION.md` and `PUBLIC-ENTRY-IMPLEMENTATION.md`, which cover the earlier identity and onboarding work. The plan itself is `IMPLEMENTATION-PLAN.md`; this file records the result.

Test counts are those reported when each phase was merged. Dates for assertions use the Africa/Lusaka reporting zone (UTC+2), not the UTC date.

## Summary

| Phase | Result | Backend / frontend unit / Playwright tests |
| --- | --- | --- |
| 0–1. Baseline and urgent fixes | Privacy and security fixes, test database switch, photo metadata removal, anonymous file names | – |
| 1a. .NET 11 | Backend, tests and database packages on .NET 11 and EF Core 11 | – |
| 1b. Folder structure | `Main/Backend` and `Main/Frontend`, four layers, split tests | 229 / 13 / – |
| 1c. Tests and services | xUnit v3, business rules moved into Application services | 229 / – / – |
| 2. Design system | Tokens, shared components, purple and side strips removed | – |
| 3. Screen redesign | New navigation and screens, phone layouts, Lusaka time zone | 229 / 23 / 20 |
| 4. Animation and feedback | Transitions, skeletons, toasts, empty and error states | – |
| 5. Backend foundations | Logging, error shape, health, protection, retry safety, audit, Swagger | 256 / 33 / 20 |
| 6. Notifications | Recipient rules, inbox, queued email, live updates | 293 / 40 / 22 |
| 7. Accounts and platform management | Sessions, recovery, platform admin area, suspension | 381 / 54 / 26 |
| 8. Release features | Legal pages, terms, account deletion, retention, checklists, exports | 435 / 66 / 30 |

## Phases 0 to 1c: baseline, upgrade, structure and services

- Reviewed the code and a sample-data demo, then closed the privacy and security problems found. Test runs moved to a SQL Server Express test database. Photo metadata is removed from uploads and anonymous complainants get neutral file names.
- Upgraded the backend, tests and database packages to .NET 11 and EF Core 11.
- Reorganised the repository into `Main/Backend` (Api, Application, Domain, Infrastructure and `ComplaintManagement.Tests`) and `Main/Frontend`. CI points at the new paths.
- Moved tests to xUnit v3 (classic runner). Moved controller logic into Application services that return a framework-free result type. The Auth, Account and Health controllers stay controllers because they are bound to identity.

## Phase 2: design system

- Colour, type, spacing, corner, shadow and motion tokens. The app is light only; colours are tokens so a dark theme can be added later.
- Shared components in `src/components/ui`: buttons, fields, cards, headers, badges, tabs, menus, messages and centred confirmation dialogs. Browser pop-ups are replaced, and sign-out is confirmed and says it affects all devices.
- All purple removed, including template assets, and coloured left-edge strips removed. The Inter font is bundled with the app. Disabled buttons show the correct cursor.
- Guard test `design-rules.test.ts` fails if purple or side strips return.

## Phase 3: screen redesign

- Grouped navigation, an account menu and Settings tabs. Rebuilt complaint details, dashboards and queue as approved in the demo.
- Public, sign-in, tracking, My complaints, notification, configuration, analytics, report, setup and error screens moved to the shared components.
- Members show as cards on phones, and wide tables fit small screens.
- Forms show missing fields and focus the first one. References are shortened with a Copy button. Each page sets its own browser title.
- Africa/Lusaka is the configurable default time zone (`ReportingOptions.TimeZoneId`, `ReportingTime`), including backend report date boundaries. Tests use the Lusaka date.

## Phase 4: animation and feedback

- Page transitions with reduced-motion support. Skeletons for lists, tables, dashboards and reports.
- Busy states, success toasts and double-click prevention. Empty states offer a next action where the role allows it.
- Errors separate network, access and server causes (`failureKind`, `failureMessage`, `canRetry`), with Retry where useful. Error boundaries and handlers for unhandled errors, plus clear not-found, access-denied, server-error and session-expired screens.

## Phase 5: backend foundations

- `Program.cs` split into small extension files. Controllers are kept (D21); the Minimal API decision was not applied beyond keeping startup small.
- Serilog rolling files (path and retention configurable) and a correlation ID taken from a safe `X-Correlation-ID` or created, and returned on the response. Request bodies, tokens and secrets are never logged. A rate-limited, size-limited endpoint receives scrubbed frontend error reports.
- One error shape with a stable `code`, plain message, field errors and an `errorReference`. FluentValidation for request models, custom exceptions and separate mappers. The reference is shown on the frontend as "Reference: …".
- Health: the main check tests the database; email settings and the storage path are also checked. The public response says only healthy or unhealthy.
- Security headers, a content security policy, HSTS in production only, response compression (secret-bearing endpoints excluded to avoid BREACH-style leaks) and database command timeouts.
- Trusted proxy headers are configurable and off by default so rate limits see the real client address. Data Protection keys persist (`AddDataProtectionKeys`) so they survive redeployments. Settings are described in `HOSTING-SETTINGS.md`.
- Retry safety through an `Idempotency-Key` header: same key and body returns the stored result, same key with a different body is a conflict (`AddRetrySafetyAndAccountAudit`).
- Account audit for SLA policy changes, sign-ins, sign-outs and lockouts, with lockouts logged as warnings. Own-complaint code was checked and left, because it is still referenced.
- Swagger summaries, response types and access notes completed.
- **Migrations:** `AddDataProtectionKeys`, `AddRetrySafetyAndAccountAudit`.

## Phase 6: notifications

- Recipient rules for every event. Registered complainants who are not members get email and an account-level inbox. A complainant reply goes to the assigned handler, or to the organization's owners and admins when unassigned. Public replies reach registered complainants; internal notes never reach them in any channel or payload. Anonymous and named guests get no email. The person who caused an event and anyone who lost access are never notified.
- Notifications show a plain-language event name, complaint title and short reference, with an unread count, mark-one-read and mark-all-read. Opening checks access and does not leak the title if access is gone.
- Email goes through a sender interface using SMTP settings from configuration or user secrets. A background queue retries with a capped count, so a request never waits for email. Messages contain the event, title, short reference and link only, and respect each person's preferences (`AddNotificationOutbox`, `AddAccountNotificationPreferences`).
- SignalR carries signals only (no complaint content). Connections use the existing access token, every group join is authorised on the server, the client refetches through the normal API, reconnects by itself, falls back to a slow refetch, and disconnects when the session ends.
- Delivery is switched off by default (`NotificationDelivery:Enabled` is false). The Mailpit test is opt-in and skipped when Mailpit is not running; instructions are in `EMAIL-TESTING.md`.
- **Migration:** `AddAccountNotificationPreferences`.

## Phase 7: accounts and platform management

- **Sessions:** a rotating refresh token in an HttpOnly, SameSite=Strict cookie scoped to the refresh path. 7 days sliding, with a 30-day absolute cap. The access token stays at 30 minutes. A refresh token used twice revokes the whole family and is audited. Sign out of all devices revokes every refresh token. The frontend restores the session on load without flashing the sign-in page.
- **Passwords and lockout:** at least 8 characters with the existing character mix. Five wrong tries lock the account for 5 minutes, logged as a warning and audited.
- **Reset codes:** 6 digits, valid 20 minutes, 5 tries, 60 seconds between resends, stored as keyed hashes (`Security:CodeHashKey`). Responses do not reveal whether an email has an account.
- **Rate limits:** sign-in 60 per IP and 10 per identifier, code requests 10 per IP, search 60 per user, admin-triggered emails 6.
- **First platform admin:** created at startup from settings when none exists. Development settings may hold a default account; a live server reads secrets from outside Git and has no default. A password change is forced at first sign-in. An existing user is never promoted. Platform admins are separate accounts with no organization roles.
- **Recovery:** each person can create 10 one-time backup codes, shown once and stored as hashes, with limited attempts and regeneration voiding the old set. Using one resets the password, verifies a new email, ends all sessions and is audited.
- **Platform admin area:** search of accounts and organizations, suspend and restore for both, add and remove platform admins (the last active one cannot be removed, suspended or deleted), basic health for database, email and background jobs. Every change needs a confirmation and a reason, and records who, what, when and why.
- **Suspension:** a suspended account cannot sign in and all its sessions end at once. A suspended organization blocks staff and new complaints and messages, keeps tracking read-only, and pauses staff emails, deadline alerts and scheduled deletion. The admin sees what is due for deletion before restoring.
- **Content wall:** platform admins cannot read complaint content through any API route, including admin search, health and audit views.
- **Migration:** `AddAccountsAndPlatformManagement`.

## Phase 8: release features

- **Legal pages:** privacy and terms pages marked as a draft until confirmed. Organization owners and admins can replace the text with versions and a "confirmed on" date. The text states that data may be kept longer during a suspension.
- **Terms acceptance:** version and time recorded per account. Registration requires acceptance, and a new version re-prompts at next sign-in with a dialog that blocks use until accepted or the person signs out. Anonymous complainants accept on the public form and it is recorded with the complaint.
- **Account deletion:** deactivation at once, 30 days to cancel (by signing in and choosing cancel), then anonymisation of the person while complaints, messages and audit records are kept. Owners must transfer ownership and handlers must reassign open complaints first, with a plain list of what blocks. The last active platform admin can never be deleted. Every step is audited.
- **Audit retention:** `AccountAudit:RetentionDays` (default 1825, five years) with a daily cleanup that logs how many records were removed.
- **Checklists:** a short, replayable first-use checklist per role, saved on the server. Steps tick themselves where the action can be detected.
- **Exports:** CSV, Excel (ClosedXML 0.105.1, MIT) and PDF (QuestPDF 2026.9.2, Community licence on the owner's statement of eligibility; see `EXPORT-LICENCES.md`). Permissions are checked on each export, every export is audited (who, view, filters, row count, time, never the data), formula injection is neutralised, and internal notes stay out for roles that cannot see them.
- **Migration:** `AddReleaseFeatures`.

## Open items carried into Phase 9

- Send a real test email through Mailpit, then turn on `NotificationDelivery:Enabled`.
- Set `Security:CodeHashKey` in production, create a second platform admin, and queue forgot-password and recovery emails so response timing does not reveal whether an account exists.
- Recheck QuestPDF eligibility if CCMS is run for a government body or a listed company.
- Fix four known problems: suspended-account sign-in not counting toward lockout, member removal not unassigning complaints, phone menu and Close buttons showing at desktop width, and the Account menu button label flagged by the accessibility scan.
- Choose the server and provider, set up backups, and run the release checks listed in Phase 9 of the plan.
