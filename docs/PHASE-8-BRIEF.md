# Phase 8 brief: Release features

Read this whole file first. Then read `docs/IMPLEMENTATION-PLAN.md` (the Phase 8 section and decisions D11, D14, D20 and D21), `docs/HOSTING-SETTINGS.md`, and the existing code for accounts (`Services/Accounts`, `AccountController`, `PlatformAdmin*`), memberships and ownership transfer, reporting and CSV export (`OrganizationReportingService`, `OrganizationAnalytics.tsx`), and the account settings screens.

## Project

CCMS is a multi-tenant complaint management system.

- Backend: .NET 11, EF Core 11, SQL Server Express. Folder `Main/Backend`, with Api, Application, Domain and Infrastructure projects plus `ComplaintManagement.Tests`.
- Frontend: React 19, Vite, TypeScript, Tailwind 4. Folder `Main/Frontend`.
- Phases 0 to 7 are done and merged. Controllers are thin. Errors use one shape with an `errorReference`. Retried creates use an `Idempotency-Key`. Notifications, live updates, sessions with refresh tokens, backup codes, platform admins, suspension and the complaint content wall exist.

## Rules

- Do not run any git command that changes anything. The owner makes every commit, push and pull request. Reading commands such as `git status` and `git diff` are fine.
- Never add attribution lines (Co-Authored-By, session links) to anything.
- Use the latest stable package versions that work together. Check each package and its licence before adding it.
- No purple anywhere in the interface. No coloured left-edge strips. Light theme only. Reuse the shared components in `Main/Frontend/src/components/ui` and keep transitions smooth.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Never log or export secrets, tokens, passwords, codes or tracking credentials.
- Move one feature at a time. Run the backend tests after each feature and fix failures before starting the next.
- If a choice is genuinely the owner's (legal wording that changes meaning, a number not given here), do not guess. Pick the safest configurable default, record it under "Decisions for the owner" in your final report, and carry on.
- Do not edit the Docs artifact. You may edit `docs/IMPLEMENTATION-PLAN.md` only to tick a Phase 8 checklist item once it is truly done and tested.

## Approved decisions to build exactly

- **Legal text:** placeholder privacy and terms text that is clearly marked as a draft until the organization confirms its own wording. Each organization confirms its wording, so the pages let an organization owner or admin replace the text for their organization, with the platform text as the default. The text must state that data may be kept longer during an organization suspension.
- **Account deletion (D14):** deactivate at once, allow 30 days to cancel, then anonymize. Anonymize the person (name, email, profile) and keep complaints, messages and audit records for the organization's records, respecting required record retention. Do not delete complainant-owned content.
- **Deletion rules:** role holders transfer duties first. An organization owner must transfer ownership, and a handler's open complaints must be reassigned. Refuse with a plain list of what is blocking. The last active platform administrator can never be removed, suspended or deleted. Deactivation ends all sessions at once, including refresh tokens and live connections.
- **Audit retention:** account audit records are kept for **5 years**. Add the setting `AccountAudit:RetentionDays` (default 1825) and a daily cleanup job that removes older records, with a log line of how many were removed.
- **PDF and Excel (D11):** QuestPDF for PDF and ClosedXML for Excel. The owner states that the person running CCMS qualifies for QuestPDF's free licence. Check the current licence terms of the QuestPDF and ClosedXML versions you install, set the QuestPDF licence type in code as that licence requires, and record the exact versions and terms in `docs/` and in your report. If the terms do not allow this use, stop that item and say so.

## Scope

Do these items in order.

1. **Privacy and terms pages.** Public pages linked from the sign-in, registration, public portal and footer areas, with a visible "draft" notice until confirmed. Organization-level replacement text for owners and admins, with versions and a "confirmed on" date.
2. **Terms acceptance.** Record which version of the terms each account accepted and when. Registration requires acceptance. After a new version is published, ask again at next sign-in with a smooth, accessible dialog, and block use of the app until accepted or the person signs out. Anonymous complainants accept the terms on the public form without an account, recorded with the complaint.
3. **Account deletion.** The full flow: a request from account settings that checks blocking duties, requires the password, deactivates at once, emails a confirmation, allows cancel within 30 days (design a safe cancellation path, such as signing in with the password and choosing "cancel deletion", and record it), and runs a daily job that anonymizes accounts past 30 days. Audit every step. Enforce the last platform administrator rule. Suspended organizations keep their cleanup paused (D20).
4. **Audit retention.** The setting and cleanup job described above, with tests.
5. **First-use checklist.** A short, replayable checklist for each role (complainant, handler, staff, organization admin and owner, platform admin), saved on the server per account, showing progress, dismissible, and replayable from account settings. Steps tick themselves where the action can be detected, and otherwise by the person. Keep it short and in plain language.
6. **Exports.** Add PDF (QuestPDF) and Excel (ClosedXML) exports alongside the existing CSV for the report and queue views where CSV exists today. Check permissions on every export (only roles that may see the data), audit every export including CSV (who, which view, filters, row count, when, never the data), and keep spreadsheet formula protection (cells starting with `=`, `+`, `-` or `@` are neutralized in CSV and Excel). PDF text must not leak internal notes or hidden fields. Remove no-longer-needed export code only if it is certainly unused.
7. **Frontend screens.** Build the pages, dialogs, settings sections and checklist using the shared components, skeletons, empty states, error references and toasts.

## Tests

The gate is that each feature is tested by every affected role. Keep every existing test passing and add tests for:

- Terms: acceptance recorded with version and time, re-prompt after a new version, anonymous acceptance recorded with the complaint, organization text override, and the suspension retention statement present.
- Deletion: blocked for an owner who has not transferred ownership and for a handler with open complaints (with the list), the last platform admin refused, immediate deactivation and session end, cancel within 30 days, anonymization on day 30 and not before, complaints and messages kept, audit records kept, and a suspended organization's cleanup still paused.
- Audit retention: records older than the setting are removed, newer ones kept, and the removed count is logged.
- Checklist: per role content, progress saved on the server, replay, and no cross-account leakage.
- Exports: each role may export only what it may view, other tenants and platform admins are refused, every export (CSV, Excel, PDF) is audited, formula injection is neutralized, PDF and Excel contain no internal notes for roles that cannot see them.
- Frontend unit tests for the terms dialog, deletion screens and checklist, and Playwright tests for registration with terms, a re-prompt after a new version, an account deletion request and cancel, and an export.

Commands:

- Backend, from `Main/Backend`:
  ```powershell
  $env:CCMS_TEST_SQLSERVER = ".\SQLEXPRESS"
  dotnet restore
  dotnet build -c Release --no-restore
  dotnet test -c Release --no-build
  ```
- Frontend, from `Main/Frontend` (run one command at a time, from a path starting with a capital `C:\`):
  ```powershell
  npm run lint
  npm run build
  npm run test
  npx playwright test
  ```
- Tests that assert dates use the Africa/Lusaka reporting zone (UTC+2). Do not use the UTC date for "today".
- Add any needed EF migration, review it, and tell the owner to run `dotnet ef database update --project ComplaintManagement.Infrastructure --startup-project ComplaintManagement.Api` from `Main/Backend`.

## Stop state

Stop when everything builds and every test passes, with all changes left uncommitted in the working tree. Do not start Phase 9.

## Final report

Finish with a short report in this order:

1. What existed before and what it is now (exports, terms, deletion, retention).
2. What changed, per item, in one or two lines each.
3. Migrations added, and what each does.
4. Test results (counts) for backend, frontend unit and Playwright. Say what you could not verify.
5. Package versions and licence terms checked for QuestPDF and ClosedXML.
6. Anything you left out or changed from this brief, and why.
7. Decisions for the owner.
8. Files the owner should look at first, with the deletion and anonymization code, the export permission checks and the licence setting listed first.
