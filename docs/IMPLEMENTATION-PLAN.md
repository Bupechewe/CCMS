# CCMS Implementation Plan

Updated with each phase. Started 2026-11-30.

This plan gives CCMS one light, purple-free design with smooth animation. It also fixes the reviewed problems and adds the missing features, in ten phases (0–9).

## Scope and way of working

- **In scope:** security and bug fixes, interface redesign, animation, backend foundations, notifications, account features, release features and release checks.
- **Theme:** light only for now. Dark theme is postponed, though colours will be tokens so it can be added later.
- **Demo first:** key screens are approved as a sample-data demo before the redesign is built. An approved design is built in full.
- **Start signal:** no project file changes until the owner says "build". The owner makes all Git commits.
- **Safety:** back up the database and attachment files before any migration or data clean-up. Test it on a restored copy first.

The findings come from reading the code and viewing the frontend with made-up data. The app was not run against its real backend, and its tests have not been run.

## Decisions

All the decisions below were confirmed on 30 November 2026.

| ID | Topic | Decision | Applies from |
|---|---|---|---|
| D1 | Footer | No "Built by CrispinIT Labs" footer. | Phase 2 |
| D2 | Backend layout | Keep Minimal APIs in one project. Split the large `Program.cs` into feature files. | Phase 5 |
| D3 | Styling | Keep Tailwind and add shared design tokens. | Phase 2 |
| D4 | Frontend state | No Zustand for now. Use React context and TanStack Query. | Phase 2 |
| D5 | Live updates | Add SignalR for unread counts, the queue and the open complaint. | Phase 6 |
| D6 | Animation | CSS and browser View Transitions, with a simple fallback. No new library. | Phase 0 demo |
| D7 | Sessions | Add a rotating refresh token so a page refresh keeps people signed in. Keep the 30-minute access token and all-device sign-out. | Phase 7 |
| D8 | Password reset | 6-digit codes lasting 20 minutes, with 5 tries and a 60-second resend wait. Store them as keyed hashes. | Phase 7 |
| D8 | Passwords and lockout | At least 8 characters, keeping the current character-type mix. Lock for 5 minutes after 5 wrong tries. | Phase 7 |
| D8 | Limits per minute | Sign-in: 60 per IP and 10 per identifier. Code requests: 10 per IP. Search: 60 per user. Admin-triggered emails: 6. | Phase 7 |
| D9 | Reset and unlock by admin | A new platform administrator only. A reset only emails a code to the user, so the admin never sees the code or password. Platform admins cannot change user emails. | Phase 7 |
| D10 | Photo metadata | SkiaSharp, after confirming its licence and photo rotation handling. | Phase 1 |
| D11 | PDF and Excel | QuestPDF for PDF and ClosedXML for Excel, only if whoever runs CCMS qualifies for QuestPDF's free licence. If not, decide again. | Phase 8 |
| D12 | Backups | Nightly full backup, keeping 14 daily and 4 weekly copies away from the database machine. | Phase 0 |
| D13 | Hosting | Serve the frontend and API from one site. The server and provider will be chosen before release. | Phase 5 |
| D14 | Account deletion | Deactivate at once, allow 30 days to cancel, then anonymize. Respect required record retention. | Phase 8 |
| D15 | Platform admin scope | Platform management: account support, plus suspending and restoring accounts and organizations, system health and managing platform admins. No access to complaint content. | Phase 7 |
| D16 | First platform admin | Created at startup from settings when no platform admin exists, in a new or existing database. Password change is forced at first sign-in. | Phase 7 |
| D17 | Admin account | Separate account that cannot own or join organizations. | Phase 7 |
| D18 | Lost email access | One-time backup codes, saved in advance, reset the password and set a new verified email. Without a code there is no recovery. | Phase 7 |
| D19 | Suspended organization | Staff are blocked from it. No new complaints or messages. Complainants can still view tracking. Staff emails and deadline alerts pause. | Phase 7 |
| D20 | Cleanup in suspension | Scheduled deletion of anonymous complaints and attachments pauses. The terms must say data may be kept longer. | Phase 7 |
| D21 | Folder structure | A Main folder holds Backend and Frontend. Docs stay at the project root, outside Main. The backend follows the owner's standard: controllers, and Api, Application, Domain and Infrastructure projects with a tests project. | Phase 1b |
| D22 | .NET version | Upgrade to .NET 11 and EF Core 11 in its own phase before the folder restructure. Use the latest stable SDK and the latest stable package versions that work together. | Phase 1a |

## Design direction

Every screen will use the navy, blue and teal already in CCMS. Indigo and all purple shades are removed.

| Use | Colour |
|---|---|
| Primary buttons, headings, page headers | Navy `#173B57`, white text on filled areas |
| Links | Deep blue `#175B83` |
| Focus rings, charts, active items | Blue `#2878A8`, light tint `#EAF3F9` |
| Success | Teal `#25856B`, darker teal for small text |
| Warning | Amber `#D99A35`, dark amber text |
| Error and destructive actions | Red `#991B1B` |
| Page and cards | `#F5F7FA` and white |

Coloured left-edge strips are removed from cards, messages and menus. The thin timeline connector shows event order. It stays.

### Layout

- **Navigation:** group items under Work, My complaints, Insights and Settings. Give each its own icon. Move Account and sign-out to a top-right menu, with a notification bell and unread count beside it.
- **Page headers:** one navy header style on all signed-in pages. Public and sign-in pages share the same colours and controls.
- **Complaint details:** status, priority, deadline and assignee at the top. Conversation, files and history sit on the left, actions on the right. Phones stack the summary, actions, then conversation.
- **Phones:** a Filters button on the queue, two-column dashboard figures and member cards instead of a wide table.
- **Settings:** one set of tabs for setup, profile, intake and members, priorities, configuration and workflows.
- **Controls:** input text at least 16 px and touch targets at least 44 px.

### Animation

| Where | Motion | Duration |
|---|---|---|
| Page changes | Fade with a short upward movement | 180 ms |
| Sign-in, account creation and sign-out | Cross-fade | 250 ms |
| Phone menu | Slide, with the backdrop fading | 220 ms |
| Dialogs and dropdown menus | Fade with slight scaling | 160 ms |
| Tabs, filters and expandable areas | Smooth indicator, expand and collapse | 200 ms |
| Success and error messages | Slide in and fade out | 200 ms |
| Loading | Skeleton shimmer and busy button labels | While loading |
| Charts, counts and new items | One short entrance or highlight | Up to 400 ms |

Durations are starting values to tune in the demo. Animation never delays an action. It is switched off for people who ask their device to reduce motion, including on public pages.

## Progress

A copy of this plan is kept in the project at docs/IMPLEMENTATION-PLAN.md. Both are updated together.

| Phase | Status | Notes |
|---|---|---|
| 0–1. Baseline and urgent fixes | Done, merged (pull request 1) | Security and privacy fixes, test database switch, photo metadata removal, anonymous file names |
| 1a. Upgrade to .NET 11 | Done, merged (pull request 2) | Passing on .NET 11 and EF Core 11 |
| 1b. Folder structure | Done, merged | Main/Backend and Main/Frontend, controllers, four layers, split tests, frontend folders. 229 backend tests, lint, build and 13 Vitest tests pass |
| 1c. Tests and services | Done | Part 1 (xUnit v3 4.0.4, classic runner) and Part 2 (service layer) are both merged. All four areas moved in one branch with all 229 backend tests passing and CI green. Auth, Account and Health controllers stay as controllers because they are identity-bound. |
| 2. Design system | Done | Tokens, shared components, bundled Inter font, centred confirmation dialogs, purple and side strips removed, with a guard test. Existing screens use the new tokens and move to the shared components in Phase 3. |
| 3. Screen redesign | Done | Grouped navigation, account menu and Settings tabs, rebuilt complaint details, phone cards for members and wide tables, form validation with focus, short references with Copy, page titles, and Africa/Lusaka as the configurable default time zone (backend date boundaries included). 229 backend tests, lint, build, 23 Vitest tests and 20 Playwright tests pass. |
| 4. Animation and feedback | Done | Page transitions with reduced-motion support, skeletons, toasts, busy states, empty states with next actions, error messages by cause with Retry, error boundaries, and server-error and session-expired screens. |
| 5. Backend foundations | Done | Serilog rolling logs and correlation IDs, one error shape with reference IDs, FluentValidation, database health check, security headers, compression exclusions, trusted-proxy and key-storage settings, idempotent retries, account and SLA auditing, and complete Swagger. 256 backend, 33 frontend and 20 Playwright tests pass. Follow-ups: record old and new values in SLA audit entries; set a retention period for account audit records with the privacy work. |
| 6. Notifications | Done, one check open | Recipient rules for every event, account inbox, queued email, unread counts and SignalR live updates with server-side checks. 293 backend, 40 frontend and 22 Playwright tests pass. Still open: send a test email through Mailpit, then turn on NotificationDelivery:Enabled after checking the queue. Decisions: named guests get no email; retention is set in Phase 8; hosting notes (one server, WebSockets, no query strings in proxy logs) go into the Phase 9 checks. |
| 7. Accounts and platform management | Done | Rotating refresh sessions, six-digit reset codes, new password and lockout rules, rate limits, first platform admin, backup-code recovery, a platform admin area with suspension of accounts and organizations, and a content wall that keeps platform accounts out of complaint data. 381 backend, 54 frontend and 26 Playwright tests pass. Open for later phases: account deletion must keep the last platform admin (Phase 8); queue account emails and set Security:CodeHashKey (Phase 9); audit retention (Phase 8). |
| 8. Release features | Done | Privacy and terms pages with organization wording and versions, recorded terms acceptance, account deletion with a 30-day cancel window and anonymization, five-year account audit retention, per-role checklists, and permission-checked, audited CSV, Excel and PDF exports. 435 backend, 66 frontend and 30 Playwright tests pass. QuestPDF 2026.9.2 is used under its Community licence on the owner's statement of eligibility. |
| 9. Release checks | Done, gate open | Four known fixes, queued account emails (no timing leak), new README and API documents, backup and restore scripts rehearsed on a throwaway database, 19 real-stack browser tests, accessibility scans for every role at 360 px and zoom, Lighthouse 100 in all four categories, 0 npm and NuGet vulnerabilities, API 95th percentile 6 to 132 ms with 10,000 complaints, and a 50-user load test with no failures. 440 backend, 70 frontend, 32 stand-in browser and 19 real-stack tests pass. Results are in docs/RELEASE-RESULTS.md and the owner's list is docs/RELEASE-CHECKLIST.md. The gate stays open until the owner accepts the remaining gaps in writing. Follow-ups chosen: unassign complaints on role change or suspension, real-stack tests in CI, and package updates after release. |
| 10. Admin panel and landing page | Done | Side panel with a phone drawer for platform administration, a new overview page as the default administration page (counts only), and a fuller public landing page. No migration. 443 backend (one Mailpit test skipped), 84 frontend, 39 stand-in browser and 21 real-stack tests pass. |

## Work plan

Phases run in number order, except that urgent fixes can proceed while the demo is being reviewed. Sizes compare effort only; they are not time estimates.

| Phase | Result | Size | Waits for |
|---|---|---|---|
| 0. Baseline and demo | Known starting point and approved screens | M | Plan approval |
| 1. Urgent fixes | Privacy holes and visible bugs closed | M | Baseline, D10 |
| 1a. Upgrade to .NET 11 | Backend, tests and database packages on .NET 11 and EF Core 11 | M | Phase 1, owner's passing test run on .NET 10 |
| 1b. Folder structure | Standard layout: Main with Backend and Frontend, controllers, four layers | L | Phase 1a |
| 1c. Tests and services | xUnit v3, and business rules moved from controllers into Application services | L | Phase 1b merged |
| 2. Design system | One light, purple-free set of components | M | Phase 1b, approved demo, D1, D3, D4 |
| 3. Screen redesign | Better desktop and phone layouts | L | Phase 2 |
| 4. Animation and feedback | Smooth transitions and clear states | M | Phase 3 |
| 5. Backend foundations | Consistent errors, logging and protection | L | Phase 1, D2, D13 |
| 6. Notifications | The right people hear about changes | L | Phase 5, D5 |
| 7. Accounts | Safer recovery, sessions and platform management | L | Phase 5, D7–D9, D15–D20 |
| 8. Release features | Legal pages, deletion, tour and exports | L | Phase 7, D11, D14 |
| 9. Release checks | Evidence that CCMS is ready | M | All earlier phases |

New screens from phases 6–8 use the same components and animation, with a short demo before each is built.

### Phase 0: Baseline and demo

- [x] Run the build, lint, backend, Vitest and Playwright tests, and record existing failures. Backend database tests need Docker.
- [ ] Back up the database and attachment files, and test a restore.
- [ ] Settle the uncommitted setting: add the connection string to development settings or user secrets before removing it from `appsettings.json`.
- [x] Check packages against their latest releases, update them, run vulnerability audits and retest.
- [x] Add continuous integration for build, tests, lint and dependency audits.
- [ ] Make a sample-data demo for desktop and phone: sign-in, dashboard, queue, complaint details, Settings, public form and animations.

**Gate:** the demo is approved and the baseline is recorded.

### Phase 1: Urgent fixes

- [x] Remove metadata from new photo uploads while keeping the correct orientation.
- [x] After a backup, clean stored photos and update their saved size and file hash. Also review identifying file names and PDF metadata, especially on anonymous complaints.
- [x] Make wrong-password sign-ins reveal nothing about unverified accounts.
- [x] Return the same registration response for new and existing emails.
- [x] Make a retention value of `0`, or a removed setting, turn its job off. Ship safe defaults, make schedules configurable, and run enabled cleanup at startup.
- [x] Log each cleanup run and its counts, and audit deletions and skips.
- [x] Remove the unused unpaged complaint list, or paginate it if something else needs it.
- [x] Fix icons overlapping typed text.
- [x] Show the Owner correctly, remove invalid actions, and test that the server rejects them.
- [x] Preserve all valid destinations after sign-in.
- [x] Load all public categories and departments, beyond the first 50.
- [x] Make the phone menu take focus, close with Escape and return focus.

**Gate:** each fix has a test, and all tests pass.

### Phase 1a: Upgrade to .NET 11

.NET 11 was released on 10 November 2026 as a Standard Term Support version, and the owner's rule is to use the latest versions. This phase is its own change, so any break is the upgrade's and not the folder moves'.

- [x] Start only after Phase 1 passes on the owner's machine on .NET 10, with the database backup taken. That passing run is the baseline to compare against.
- [x] Install the latest stable .NET 11 SDK on the owner's machine, and use the same one in CI.
- [x] Change the target version of the API and test projects to .NET 11, and update the packages that follow it, including EF Core 11, to their latest stable versions.
- [x] Check that the test database tooling, the mail library and SkiaSharp all support .NET 11 before relying on them.
- [x] Fix build errors and warnings the upgrade causes, and read the release notes for changes in behaviour that tests may not catch.
- [ ] Run the existing migrations against a copy of the database, and confirm that no new migration is needed or that the new one is reviewed.
- [x] Run the dependency vulnerability audit again.

**Gate:** the build and every test give the same results as the .NET 10 baseline, and startup, sign-in and a complaint round trip work against SQL Server. The owner commits it separately.

### Phase 1b: Folder structure

This follows the owner's standard layout. Each step is a separate change with the build and all tests passing before the next one starts.

- [x] **Step 1, move folders only.** Create `Main/Backend` and `Main/Frontend`, and move the API, tests and web projects into them with `git mv` so history stays. Rename the projects to the standard names, and update the solution, project references, CI paths and scripts. Keep `docs` at the project root, outside `Main`.
- [x] **Step 2, replace route lists with controllers.** Split the roughly 2,200-line `Program.cs` into controller classes grouped by area, keeping every URL, response and rule the same. `Program.cs` keeps only start-up and the documented middleware order.
- [x] **Step 3, split the API into four layers.** Api holds controllers, middleware, policies and thin job wrappers. Application holds services, interfaces, DTOs, validators, mappings and exceptions. Domain holds entities only. Infrastructure holds the database context, migrations, email, logging, health checks and the jobs. Check that Application and Domain never reference Infrastructure or the web framework.
- [x] Split the roughly 8,000-line test file by area, and put the tests in the folders the standard names.
- [x] Move the frontend into the standard `src` folders: api, app, features, components, pages, hooks, styles and assets.
- [x] Confirm before removing stray backup, recovery and SQL files. Move the demo PDF out of the API folder.

**Gate:** before and after each step, the build, lint, every test and the browser tests give the same results, and the API's URLs and responses are unchanged. The owner commits each step separately.

### Phase 1c: Test framework and service layer

This follows Phase 1b, which is merged with all 229 backend tests passing. The two parts are separate branches, and each is committed on its own by the owner.

**Part 1, xUnit v3. Done and merged.** The tests now use xunit.v3 4.0.4 with the classic runner, so test.runsettings and the CI test step are unchanged.

Check that xUnit v3 supports .NET 11, and note its current stable version.

Replace the xunit package with xunit.v3, and make the test project an executable.

Move IntegrationTestBase and SqlServerFixture to the ValueTask lifecycle.

Recheck test.runsettings, the CI test step and dotnet test on .NET 11.

Gate: the same 229 tests pass locally and in CI, with no change in what they check.

**Part 2, service layer. Done and merged.** Controller logic for memberships and invitations, complaints, attachments, activity, intake, communication, reporting and organization configuration now lives in Application services, delivered as one branch and one merge. A controller keeps only HTTP work: it reads the request, calls a service, and maps the returned result to a status code. Services return a framework-free result type, so Application never depends on the web framework. Routes, status codes and JSON bodies are unchanged. The Auth, Account and Health controllers were deliberately kept as controllers because they are bound to identity and the HTTP pipeline.

Gate met: 229 backend tests pass unchanged, the build is clean and CI is green.

Phase 5 builds on these services for consistent errors, validation and idempotency, so this part comes before it.

Gate: after each area, the existing tests pass unchanged, the build is clean, and the owner commits that area separately.

### Phase 2: Design system

- [x] Define tokens for colour, type, spacing, corners, shadows and motion. Set the app to light only.
- [x] Build shared buttons, fields, cards, headers, badges, tabs, menus, messages and centred confirmation dialogs.
- [x] Replace every indigo class and hex value, including template assets. Add an automated check against purple returning.
- [x] Remove coloured left-edge strips.
- [x] Bundle the font with the app, apply the control sizes and fix disabled-button cursors.
- [x] Replace browser pop-ups, and confirm sign-out and other sensitive actions. Say that sign-out affects all devices.
- [x] Leave out the CrispinIT Labs footer credit.

**Gate:** no purple or side strips remain, and keyboard and contrast checks pass.

### Phase 3: Screen redesign

- [x] Rebuild navigation, the account menu and Settings tabs.
- [x] Redesign complaint details, dashboards and the queue as approved.
- [x] Apply the design to public, sign-in, tracking, My complaints, notification, configuration, analytics, report, setup and error screens.
- [x] Show members as cards on phones and fit other wide tables to small screens.
- [x] Keep submit buttons usable, then show missing fields and focus the first one.
- [x] Shorten displayed references and add a Copy button.
- [x] Give each page its own browser title.
- [x] Use Africa/Lusaka as the configurable default for times and report date ranges, including backend date boundaries.

**Gate:** screens match the approved demo at desktop and 360 px widths. Anything changed is agreed first.

### Phase 4: Animation and feedback

- [x] Add the approved transitions and reduced-motion behaviour.
- [x] Add skeletons for lists, tables, dashboards and reports.
- [x] Add busy states and success messages, and prevent double clicks.
- [x] Give empty states a suitable next action where the role allows it.
- [x] Separate network, access and server errors, with a Retry button where useful.
- [x] Add an error boundary, handlers for unhandled errors, and clear not-found, access-denied, server-error and session-expired screens.

**Gate:** transitions are smooth on a phone, and reduced motion works.

### Phase 5: Backend foundations

- [x] Apply D2, moving one feature at a time with tests passing.
- [x] Add rolling Serilog files and request correlation IDs. Never log secrets, and report scrubbed frontend errors.
- [x] Use consistent error responses, custom exceptions, FluentValidation and separate mappers. Show error reference IDs on screen. Services keep returning results; the custom exceptions stay available for unexpected failures.
- [x] Make the main health check test the database, and check other dependencies without exposing details.
- [x] Add security headers, production HSTS, response compression and database command timeouts. Check compression safety for responses containing secrets.
- [x] Configure trusted proxy headers for correct rate limits, and keep encryption keys across redeployments.
- [x] Prevent duplicate complaints, messages and uploads when requests are retried.
- [x] Audit SLA policy changes, sign-ins, sign-outs and lockouts. Log lockouts as warnings.
- [x] Remove confirmed unused own-complaint code. Checked: the remaining branches are still referenced by the frontend or tests, so nothing was removed.
- [x] Complete Swagger summaries, response types and access notes. Check whether both API document packages are needed.

**Gate:** old and new tests pass, and key endpoints are checked in Swagger against SQL Server.

### Phase 6: Notifications

- [x] Deliver updates to registered complainants who are not organization members, by email and in an account-level inbox.
- [x] Open complainant notifications on the tracking page, and staff notifications on the complaint page.
- [x] Tell the assigned handler about complainant replies. If unassigned, tell the organization's administrators.
- [x] Tell registered complainants about public replies. Internal notes never reach them.
- [x] Show a plain-language event name, complaint title and reference, with an unread count.
- [ ] Configure and test email delivery in a safe test inbox.
- [x] Add SignalR, with access checks and refetching of permitted data.

**Gate:** tests show each event reaches only the intended people.

### Phase 7: Accounts and platform management

- [x] Apply the approved password-reset, password, lockout and rate-limit rules.
- [x] Add the approved session design, with token rotation, reuse detection, revocation and request-forgery protection.
- [x] At startup, create the first platform admin if none exists. Use a default account in development settings only. A live server reads secrets from outside Git and has no default. Force a password change, never promote an existing user, and log a warning if setup cannot proceed.
- [x] Add platform-admin reset and unlock, and an account audit view. A reset emails a code to the user, never to the admin, and does not let admins change user emails. Let users create backup codes in account settings. Show them once, store only hashes, allow one use each and limit attempts. Recovery verifies the new email, ends existing sessions and is audited.

**Platform management**

- [x] Add a platform admin area where admins can search accounts and organizations.
- [x] Suspend and restore accounts. Suspension blocks sign-in and ends existing access.
- [x] Suspend and restore organizations. Block staff and new complaints or messages, keep complainant tracking view-only, and pause staff emails, deadline alerts and scheduled deletion. Before restoring, show what is due for deletion at the next cleanup.
- [x] Show basic health for the database, email delivery and background jobs.
- [x] Add and remove platform admins, using separate accounts with no organization roles. The last active one cannot be removed, suspended or deleted.
- [x] Require confirmation and a reason for admin changes. Record who acted, what changed, when and why.
- [x] Block platform admin access to complaint content in the API, including admin search, health and audit views.

**Gate:** tests cover recovery, expiry, refresh, revocation and cross-organization access. They also cover suspension, the last-admin rule and the complaint content block.

### Phase 8: Release features

- [x] Add privacy and terms pages. The organization confirms their wording. State that data may be kept longer during a suspension.
- [x] Record terms acceptance and version, and ask again after a change.
- [x] Add account deletion as approved. Role holders transfer duties first, and the last platform administrator cannot be removed.
- [x] Account deletion must refuse to remove the last active platform administrator. Decide how long account audit records are kept, and add the cleanup setting (for example AccountAudit:RetentionDays).
- [x] Add a short, replayable first-use checklist for each role, saved on the server.
- [x] Confirm QuestPDF eligibility, then add PDF exports with QuestPDF and Excel exports with ClosedXML. Check the licences of the package versions installed. Check permissions, audit every export including CSV, and keep spreadsheet formula protection.

**Gate:** each feature is tested by every affected role.

### Phase 9: Release checks

- [x] Update the main README, replace the web template README and refresh progress and API documents for the new layout.
- [ ] Set up and test the backup schedule, restore and recovery steps. Scripts and restore rehearsal done; scheduling, off-machine copies and encryption remain with the owner.
- [ ] Set Security:CodeHashKey in production, create a second platform admin, and queue forgot-password and recovery emails so response timing does not hint whether an account exists. Emails are queued (done); the production key and second admin remain with the owner.
- [ ] Send a test email through Mailpit, then turn on NotificationDelivery:Enabled after checking the queue. Run one server, allow WebSockets in the proxy, and keep query strings out of proxy logs.
- [ ] Recheck QuestPDF eligibility if CCMS will be run for a government body or a listed company.
- [x] Fix four known problems: suspended-account sign-in not counting toward lockout, member removal not unassigning complaints, phone menu and close buttons showing at desktop width, and the Account menu button label flagged by the accessibility scan.
- [ ] Choose the server and provider, and check database limits and licence costs. Configure production email, health monitoring and job failure alerts.
- [x] Run all tests, extending Playwright coverage to the main journeys.
- [ ] Check 360 px, 200% zoom, keyboard use, accessibility and a real phone. Automated scans, zoom and keyboard checks done; a real phone and screen reader remain.
- [ ] Run Lighthouse, dependency audits and an OWASP ZAP baseline scan. Lighthouse and audits done; ZAP not run (not installed).
- [x] Measure common API response times and the first-load size, and load-test if many simultaneous users are expected.

**Gate:** results are recorded, and any remaining gap is accepted in writing.

### Phase 10: Admin panel, overview and landing page

- [x] Replace the administration header tabs with a side panel: fixed on desktop, a drawer on phones that holds keyboard focus while open.
- [x] Add the overview page and `GET /api/admin/overview`, which returns account, organization and administrator counts and reads no complaint data.
- [x] Rework the landing page: hero with a product preview, how it works, who it is for, features, privacy and trust, and a closing action.
- [x] Add tests for each, including accessibility scans at desktop and 360 px.

**Gate:** the build is clean and all tests pass.

## Done checks and risks

A phase is done when it builds on the owner's machine, tests pass and its gate is met. Database-related API changes are also checked against SQL Server. Anything not built or tested is listed.

| Risk | How the plan handles it |
|---|---|
| Photo clean-up changes stored evidence | Confirm retention duties, back up first, trial on a copy and verify new sizes and hashes. |
| A migration harms existing data | Back up, rehearse on a restored copy and keep recovery steps ready. |
| Redesign breaks working journeys | Change shared components first, then screens in small groups. Update tests deliberately and keep their behaviour checks. |
| Animation feels slow or distracting | Review it in the demo, test a real phone and respect reduced motion. |
| Notifications expose private information | Check permissions at delivery and display. Keep internal notes and unnecessary complaint details out of messages. |
| A broad plan grows during delivery | Release in phase order. Discuss new work before adding it. |

### Left out for now

- Dark theme.
- Usage analytics, Google sign-in, load balancing and a separate content delivery network.
- Two-factor sign-in. Postponed to later. It remains recommended for platform admins before real use.
