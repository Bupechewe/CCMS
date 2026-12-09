# Phase 9 brief: Release checks

Read this whole file first. Then read `docs/IMPLEMENTATION-PLAN.md` (the Phase 9 section and "Done checks and risks"), `docs/HOSTING-SETTINGS.md`, `docs/EMAIL-TESTING.md`, `docs/EXPORT-LICENCES.md`, the root `README.md`, and `Main/Frontend/README.md`.

## Project

CCMS is a multi-tenant complaint management system.

- Backend: .NET 11, EF Core 11, SQL Server Express. Folder `Main/Backend`, with Api, Application, Domain and Infrastructure projects plus `ComplaintManagement.Tests`.
- Frontend: React 19, Vite, TypeScript, Tailwind 4. Folder `Main/Frontend`.
- Phases 0 to 8 are done and merged. This phase makes CCMS ready for release. It adds no new features.

## Rules

- Do not run any git command that changes anything. The owner makes every commit, push and pull request. Reading commands such as `git status` and `git diff` are fine.
- Never add attribution lines (Co-Authored-By, session links) to anything.
- Use the latest stable package versions that work together. Check each package and its licence before adding it, and prefer tools run with `npx` over new project dependencies.
- No purple anywhere in the interface. No coloured left-edge strips. Light theme only. Reuse the shared components in `Main/Frontend/src/components/ui`.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Never touch the owner's real development database. Create a throwaway database for any rehearsal or real-stack run, and drop only that database. Keep database creation and drop commands in separate commands from other work.
- Never log or print secrets, tokens, passwords or codes. Do not commit generated reports containing personal data.
- Move one item at a time. Run the backend tests after each backend change and fix failures before moving on.
- If a choice is genuinely the owner's (the server, the provider, real production values), do not guess. Write it into the owner checklist and carry on.
- Do not edit the Docs artifact. You may edit `docs/IMPLEMENTATION-PLAN.md` only to tick a Phase 9 checklist item once it is truly done. Leave unticked anything that needs the owner.

## Scope

Do these items in order.

1. **Fix four known problems.** Each gets a test.
   - Signing in to a suspended account must count wrong passwords toward lockout, the same as any account, and must not reveal more than before.
   - Removing a member from an organization must unassign their open complaints (assigned to them in that organization), audit it, and notify the organization's administrators.
   - The phone menu button and its Close button show at desktop width. Find the cause (the shared component styles probably override the "hide on large screens" utilities, for example through CSS layer order) and fix it at the cause. Check every other element that uses a hide-at-breakpoint utility alongside a shared component.
   - The accessibility scan flags the "Account menu" button's label. Give it a name that matches its visible text, fix the cause, and remove any scan exclusion for it.
2. **Close the email timing leak.** Forgot-password and recovery send email during the request, so response time can hint whether an account exists. Queue those emails through the existing background queue, so the response time is the same for known and unknown addresses. Keep the identical response bodies. Add a test that compares the two paths.
3. **Documentation.**
   - Rewrite the root `README.md` for the new layout (what CCMS is, folder layout, prerequisites, running the backend and frontend, tests, migrations, configuration, links to the docs).
   - Check `Main/Frontend/README.md` is accurate and not the Vite template.
   - Refresh `docs/BACKEND-PROGRESS.md` and the API documents (`docs/*-API.md`) so they match the controllers, routes, error shape, idempotency header, sessions and exports as they are now. Move outdated files to `docs/archive` rather than deleting them.
   - Write `docs/RELEASE-CHECKLIST.md` for the owner (see "Owner checklist" below), in plain language, with exact settings names.
4. **Backup and restore rehearsal.** Write a script and short instructions to back up the SQL Server database and the attachment storage folder together, and to restore both. Rehearse the full cycle on a throwaway database and a temporary storage folder: back up, drop the throwaway database, restore, and confirm complaints, messages and attachments (including file hashes) match. Do not set up a schedule on the owner's machine. Document how to schedule it on the chosen server, and record the rehearsal result.
5. **Real-stack journeys.** The Playwright suite uses a mocked API. Add a small suite that runs the main journeys against the real API on a throwaway database, started and removed by the test setup (never the owner's database). Cover at least:
   - a first platform admin signs in and is forced to change the password;
   - an organization owner registers and verifies, creates an organization and completes setup;
   - a public complaint is submitted (with a retry using the same idempotency key creating only one complaint) and tracked;
   - a handler sees it, replies publicly, and the registered complainant sees the reply and the unread count;
   - a page reload keeps the session through the refresh token;
   - an export downloads and is audited;
   - an account deletion request and its cancellation.
   Keep the existing mocked suite as it is. Make the real-stack suite a separate Playwright project that is easy to run on its own.
6. **Accessibility, small screens, zoom, keyboard.** Run automated accessibility scans (axe through Playwright) on every main screen for each role at 360 px width and with a 200 percent zoom equivalent, and fix every finding at its cause. Check keyboard-only use of: sign-in, the account menu, the phone menu, the confirmation dialog, the terms dialog, tabs, the complaint page and the admin area (focus order, visible focus, no traps, Escape behaviour, focus returns). Check that reduced motion removes the animations. List anything you cannot check without a real phone or screen reader in the report.
7. **Performance and size.**
   - Record the first-load size of the public portal and the workspace (JavaScript, CSS, fonts). Reduce anything obviously avoidable (for example lazy-load the export or chart code), without changing behaviour.
   - Seed a throwaway database with realistic data (for example 10,000 complaints across 5 organizations) and measure response times of the common API calls (sign-in, complaint queue, complaint detail, dashboard, report summary, notifications). Record median and 95th percentile. Fix any query that is clearly slow (add an index in a reviewed migration if needed).
   - If many simultaneous users are expected, run a modest load test (for example 50 simultaneous users for one minute) with a tool run through `npx` or a single downloaded binary, against the throwaway database, and record results. Do not leave the tool in the project.
8. **Security checks.**
   - Run `npm audit` and the NuGet vulnerability check, and record the results.
   - Run Lighthouse (through `npx lighthouse`) on the sign-in page, the public portal, and the workspace dashboard on mobile and desktop settings, and record the scores. Fix cheap findings (labels, contrast, meta tags, image sizes).
   - Run an OWASP ZAP baseline scan against the throwaway API and frontend if Docker or ZAP is available. If neither is available, write the exact commands the owner can run and say it was not run.
   - Review response headers, cookie flags and error responses once more against `docs/HOSTING-SETTINGS.md`.
9. **Record results.** Write `docs/RELEASE-RESULTS.md` with the date, test counts, audit results, Lighthouse scores, ZAP result or "not run", accessibility findings and fixes, first-load sizes, API timings, backup rehearsal result, and a list of remaining gaps with a short plain description of each, so the owner can accept them in writing.

## Owner checklist (write this into docs/RELEASE-CHECKLIST.md)

Items only the owner can do. Give each one the exact setting, command or screen, and what "done" looks like.

- Choose the server and hosting provider, and check database limits (SQL Server Express limits), licence costs and the QuestPDF eligibility for whoever runs CCMS (not for a government body or a listed company without a commercial licence).
- Production settings from outside Git: `Security:CodeHashKey`, the first platform admin settings, the connection string, the Data Protection key storage, the email (SMTP) settings, the trusted proxy settings and the hosting URL settings. List each name and what it controls.
- Create a second platform admin. The only one cannot be removed or suspended.
- Send a test email through Mailpit (see `docs/EMAIL-TESTING.md`), then turn on `NotificationDelivery:Enabled` after checking the queue.
- Run one server instance, allow WebSockets in the proxy, and keep query strings out of proxy logs.
- Schedule backups and test a restore on the chosen server.
- Configure production email, health monitoring and job failure alerts.
- Confirm the privacy and terms wording with each organization.
- Test on a real phone and with a screen reader.
- Accept the remaining gaps listed in `docs/RELEASE-RESULTS.md` in writing.

## Tests

The gate is that results are recorded and any remaining gap is accepted in writing. Keep every existing test passing and add tests for the four fixes, the email timing change, and the real-stack journeys.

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

Stop when everything builds and every test passes, with all changes left uncommitted in the working tree. Do not start any new feature.

## Final report

Finish with a short report in this order:

1. What changed, per item, in one or two lines each.
2. Migrations added, and what each does.
3. Test results (counts) for backend, frontend unit, mocked Playwright and the real-stack suite. Say what you could not verify.
4. The key numbers: audit results, Lighthouse scores, first-load sizes, API timings, backup rehearsal result.
5. Remaining gaps, each in one plain sentence, for the owner to accept.
6. Anything you left out or changed from this brief, and why.
7. Decisions for the owner.
8. Files the owner should look at first.
