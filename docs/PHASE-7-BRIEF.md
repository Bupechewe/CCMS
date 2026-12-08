# Phase 7 brief: Accounts and platform management

Read this whole file first. Then read `docs/IMPLEMENTATION-PLAN.md` (the Phase 7 section and decisions D7, D8, D9, D13, D15 to D20 and D21), `docs/HOSTING-SETTINGS.md`, and the existing account code (`AuthController`, `AccountController`, `Services/Accounts`, `AccountAudit.cs`, the auth store and `LoginPage.tsx` in the frontend).

## Project

CCMS is a multi-tenant complaint management system.

- Backend: .NET 11, EF Core 11, SQL Server Express. Folder `Main/Backend`, with Api, Application, Domain and Infrastructure projects plus `ComplaintManagement.Tests`.
- Frontend: React 19, Vite, TypeScript, Tailwind 4. Folder `Main/Frontend`.
- Phases 0 to 6 are done and merged. Controllers are thin. Errors use one shape with an `errorReference`. Retried creates use an `Idempotency-Key`. Account audit events and Data Protection keys already exist. Notifications and a live SignalR connection exist.

## Rules

- Do not run any git command that changes anything. The owner makes every commit, push and pull request. Reading commands such as `git status` and `git diff` are fine.
- Never add attribution lines (Co-Authored-By, session links) to anything.
- Use the latest stable package versions that work together. Check each package before adding it.
- No purple anywhere in the interface. No coloured left-edge strips. Light theme only. Reuse the shared components in `Main/Frontend/src/components/ui` and keep transitions smooth (no abrupt switches on sign-in, sign-out or suspension screens).
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Never log, store in plain text, return in a response, or put in an email: passwords, reset codes, backup codes, refresh tokens or tracking credentials. Store codes and refresh tokens only as keyed hashes.
- Move one feature at a time. Run the backend tests after each feature and fix failures before starting the next.
- If a choice is genuinely the owner's (wording that changes meaning, a provider, a number not given here), do not guess. Pick the safest configurable default, record it under "Decisions for the owner" in your final report, and carry on.
- Do not edit the Docs artifact. You may edit `docs/IMPLEMENTATION-PLAN.md` only to tick a Phase 7 checklist item once it is truly done and tested.

## Approved decisions to build exactly

- **Sessions (D7):** a rotating refresh token keeps people signed in across page refreshes. The access token stays at 30 minutes. Refresh token lifetime is **7 days**, sliding (each use extends it, up to a configurable absolute cap you propose and record). "Sign out of all devices" stays and revokes every refresh token.
- **Passwords and lockout (D8):** at least 8 characters, keeping the current character-type mix. Five wrong tries lock the account for 5 minutes. Lockouts are logged as warnings and audited.
- **Reset codes (D8):** 6-digit codes, valid 20 minutes, 5 tries, 60-second wait before a resend. Store them as keyed hashes. The reset response must not reveal whether an email has an account.
- **Limits per minute (D8):** sign-in 60 per IP and 10 per identifier. Code requests 10 per IP. Search 60 per user. Admin-triggered emails 6. Use the trusted-proxy settings from Phase 5 so the real client address is used.
- **Admin reset and unlock (D9):** only a platform administrator. A reset only emails a code to the user, so the admin never sees a code or password. Admins cannot change user emails.
- **Platform admin scope (D15):** support for accounts, suspending and restoring accounts and organizations, system health, and managing platform admins. No access to complaint content.
- **First platform admin (D16):** created at startup from settings when none exists, in a new or existing database. Development settings may hold a default account. A live server reads secrets from outside Git and has no default. The password change is forced at first sign-in. Never promote an existing user. Log a warning if setup cannot proceed.
- **Admin account (D17):** a separate account that cannot own or join organizations and has no organization roles.
- **Lost email access (D18):** backup codes. Each person may create **10 one-time codes** in account settings. Show them once, store only hashes, allow one use each, limit attempts, and let the person regenerate a new set (which voids the old set). Using a code resets the password and sets a new verified email, ends all existing sessions, and is audited. Without a code there is no recovery.
- **Suspended account:** sign-in is blocked and **all sessions end at once**, including every refresh token and any live SignalR connection.
- **Suspended organization (D19):** staff are blocked from it. No new complaints or messages are accepted. Complainants can still view tracking, read-only. Staff emails and deadline alerts pause. Before restoring, show what is due for deletion at the next cleanup.
- **Cleanup in suspension (D20):** scheduled deletion of anonymous complaints and attachments pauses while the organization is suspended.
- **Audit retention:** not decided. Keep records and note in your report where a retention setting would go. The owner sets the period in Phase 8.

## Scope

Do these items in order.

1. **Audit what exists.** Report a short table of the current sign-in, session, reset, lockout and rate-limit behaviour before changing anything. Keep what is already correct.
2. **Passwords, reset, lockout, limits.** Apply the approved rules above, with tests for every number (5 tries, 20 minutes, 60 seconds, lockout length, limits).
3. **Sessions.** Add the rotating refresh token with reuse detection (a refresh token used twice revokes the whole token family and audits it), revocation, and request-forgery protection. Prefer an HttpOnly, Secure, SameSite cookie scoped to the refresh path, with a check that blocks cross-site refresh requests. The frontend restores the session on page load by refreshing, shows no flash of the sign-in page while doing so, and signs out cleanly (with the existing smooth transition) when refresh fails. Keep the 30-minute access token and the SignalR token flow working.
4. **First platform admin.** Implement D16 and D17. Add a platform-admin role that is separate from organization roles, enforced in the API and not only in the interface.
5. **Admin account tools.** Platform-admin reset and unlock for users, per D9, and an account audit view (who, what, when, why). Backup codes in account settings per D18, with the recovery flow on the sign-in page.
6. **Platform admin area.** A separate area, visible only to platform admins, with:
   - Search of accounts and organizations (60 per minute per user), never returning complaint content.
   - Suspend and restore accounts (D15) and organizations (D19, D20). Require a confirmation and a reason for every admin change, and record who acted, what changed, when and why. The user whose account is suspended sees a plain explanation on sign-in.
   - Basic system health: database, email delivery and background jobs, summarized.
   - Add and remove platform admins using separate accounts. The last active one cannot be removed, suspended or deleted.
7. **Complaint content wall.** Block platform admin access to complaint content in the API, including admin search, health and audit views. Add tests that prove it from every admin endpoint and from the normal complaint endpoints.
8. **Frontend screens.** Build the admin area, the backup-code screens, the lockout and suspended messages, and the recovery flow, using the shared components, skeletons, empty states, error references and toasts.

## Tests

The gate is that tests show the access and recovery rules hold. Keep every existing test passing and add tests for:

- Each approved number and rule above, including the exact edges (the 5th and 6th wrong try, 19:59 and 20:01 minutes, the 60-second resend wait).
- Account enumeration: reset and sign-in answers look the same for known and unknown emails.
- Refresh rotation, reuse detection, revocation, sign out of all devices, expiry, and cross-site refresh rejection.
- Suspension: sign-in blocked, refresh blocked, existing access token rejected at once (or the shortest practical time you can justify, and say how long), SignalR disconnected.
- Backup codes: shown once, hashed, one use, attempt limits, regeneration voids the old set, recovery ends all sessions.
- Platform admin separation: cannot own or join organizations, cannot read complaint content, cannot change user emails, never sees a reset code or password, cannot remove or suspend the last active admin.
- Organization suspension: staff blocked, new complaints and messages refused, tracking still readable, emails and deadline alerts paused, cleanup paused.
- Every admin change records who, what, when and why, and refuses an empty reason.
- Cross-tenant checks: an organization owner cannot reach platform admin endpoints.
- Frontend unit tests for the session restore, lockout and recovery screens, and Playwright tests for sign-in with refresh across a page reload, an admin suspending an account, and a backup-code recovery.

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

Stop when everything builds and every test passes, with all changes left uncommitted in the working tree. Do not start Phase 8.

## Final report

Finish with a short report in this order:

1. The table of what existed before and what it is now (sign-in, sessions, reset, lockout, limits).
2. What changed, per item, in one or two lines each.
3. Migrations added, and what each does.
4. Test results (counts) for backend, frontend unit and Playwright. Say what you could not verify.
5. Anything you left out or changed from this brief, and why.
6. Decisions for the owner.
7. Files the owner should look at first, with the security-critical ones (refresh token handling, platform admin role checks, the complaint content wall, backup codes) listed first.
