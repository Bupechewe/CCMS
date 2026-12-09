# Release results

Date: 8 December 2026. Measured on the development computer (Windows 11, .NET 11, Node 26, SQL Server Express), always on throwaway databases. Nothing has been deployed.

## Tests

| Suite | Result |
|---|---|
| Backend (`dotnet test -c Release`) | 440 passed, 1 skipped, 0 failed (441) |
| Frontend unit tests (Vitest) | 70 passed |
| Browser tests with a stand-in API (Playwright) | 32 passed |
| Browser journeys and screen checks on the real stack (`npm run test:real`) | 19 passed (7 journeys, 12 screen, keyboard and motion checks); no throwaway database left behind |
| Lint and production build | Clean |

The one skipped backend test sends an email to Mailpit, which is not installed. No database migration was added, and the model has no unrecorded changes.

The real-stack journeys cover: the first administrator's forced password change; an owner registering, verifying, creating an organization and completing setup; a guest complaint retried with the same key and then tracked; a handler's public reply reaching the complainant; a page reload keeping the session; an export with its audit record; and an account deletion requested and cancelled. This suite is run by hand; it is not part of continuous integration.

## Dependency audits

| Check | Result |
|---|---|
| `npm audit` (all, and without development packages) | 0 vulnerabilities |
| `dotnet list package --vulnerable --include-transitive` | No vulnerable packages in any project |

Some frontend packages have newer patch or minor releases, and TypeScript 7 exists. None was upgraded during the release checks.

## Lighthouse 13.7.0

Production build served locally, with a signed-in browser for the dashboard. Scores are performance / accessibility / best practices / SEO.

| Page | Mobile | Desktop | Mobile LCP | Desktop LCP |
|---|---|---|---|---|
| Sign-in | 100 / 100 / 100 / 100 | 100 / 100 / 100 / 100 | 0.8 s | 0.2 s |
| Public portal | 100 / 100 / 100 / 100 | 100 / 100 / 100 / 100 | 1.4 s | 0.4 s |
| Workspace dashboard | 100 / 100 / 100 / 100 | 100 / 100 / 100 / 100 | 1.7 s | 0.5 s |

The first run scored 82 for SEO everywhere (no page description, no `robots.txt`), 90 for desktop performance on the public portal (the page jumped when the form loaded) and found dashboard count links whose spoken name differed from the visible number. All were fixed. Remaining advisory notes: one render-blocking stylesheet, and the sign-in page loads some code it does not use at once.

## OWASP ZAP

**Not run.** Neither Docker nor ZAP is installed here. The commands are in the [release checklist](RELEASE-CHECKLIST.md).

## Response headers, cookies and errors

Checked against the running application outside development mode.

- API responses send a restrictive content security policy, `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a permissions policy and a correlation id. HSTS is sent only in production (covered by tests).
- The refresh cookie is `HttpOnly`, `Secure`, `SameSite=Strict`, limited to `/api/auth/refresh`; the refresh call is refused without its header.
- Errors have one shape with a reference id and no internal details, including unknown routes, wrong methods, broken JSON and wrong content types.
- Swagger is not available, and another site's origin is not allowed.
- **Fixed:** the API named its server software (`Server: Kestrel`), and several signed-in responses with complaint data had no `Cache-Control`. Every `/api` response is now `private, no-store`.
- The headers for the web pages themselves depend on the web server chosen; see [hosting settings](HOSTING-SETTINGS.md).

## Accessibility

Automated scan (axe, WCAG 2.0 to 2.2 A and AA plus best practices) and a sideways-scrolling check on every main screen, for visitors, owner, handler, complainant and platform administrator, at 360 px wide and at 640 px (a 1280 px window at 200% zoom). Also scanned: the open phone menu, the open account menu, a confirmation dialog, the submission receipt, the forced password change and the terms dialog. Final result: no findings.

Keyboard-only checks passed for sign-in, the skip link, the account menu, the phone menu, a confirmation dialog, a reason dialog in the admin area, the terms dialog, settings and admin tabs and the complaint page. With reduced motion requested, no animation or transition remains.

| Found | Fixed by |
|---|---|
| Phone menu and Close buttons showed at desktop width | Shared component styles moved into the components layer, so screen-size classes win |
| Account menu button's name did not include its visible text | The name now starts with the visible initials |
| A checklist button's name did not match its visible text | Reworded |
| Error pages inside the application had a second main landmark | They use a plain container there |
| Dashboard count links were named "1003" while showing "1,003" | Same formatting in both |
| Closing the account menu lost the keyboard position | Focus returns to the menu button |
| Closing a confirmation or reason dialog did not return the focus | The dialog is closed before it is removed |
| Tab could reach the page behind the open phone menu | The page behind is inert while the menu is open |

**Cannot be checked without real devices:** how a screen reader actually reads pages and messages (NVDA, TalkBack, VoiceOver), touch behaviour and target comfort, the on-screen keyboard covering fields, iPhone Safari behaviour, real zoom and large-text settings on phones, and file upload from a phone camera. Only Chromium was used.

## First-load sizes

Compressed (gzip) transfer for a first visit with nothing cached.

| Page | JavaScript | CSS | Fonts |
|---|---|---|---|
| Public portal | 135 KB | 11 KB | 47 KB |
| Sign-in | 169 KB | 11 KB | 47 KB |
| Landing page | 130 KB | 11 KB | 47 KB |
| Workspace dashboard (signed in) | 153 KB | 11 KB | 47 KB |

All are within the 250 KB JavaScript budget. Pages, charts and live updates already load separately, and report files are made on the server, so nothing was changed.

## API response times

Data: 5 organizations, 10,000 complaints (2,000 each), 30,000 messages, 10,000 deadline records, 20,000 notifications, 54 accounts. Times in milliseconds, one request at a time, as an organization administrator.

| Call | Median | 95th percentile |
|---|---|---|
| Sign-in | 68 | 98 |
| Complaint queue | 13 | 14 |
| Complaint queue, page 20 | 14 | 16 |
| Complaint queue, search | 13 | 15 |
| Complaint detail | 4 | 6 |
| Complaint messages | 4 | 6 |
| Dashboard | 94 | 110 |
| Dashboard activity | 22 | 29 |
| Report summary (90 days) | 97 | 132 |
| Notifications | 5 | 7 |
| Unread count | 8 | 10 |

**Load test:** 50 signed-in people for one minute, each pausing about a second between screens: 2,958 requests (49 a second), no failures, no errors in the log, median 12 ms, 95th percentile 76 ms, slowest 444 ms. The slowest screens under load were the report summary (95th percentile 241 ms) and the dashboard (151 ms). Every call is within the 400 ms aim, so no index or query was changed and no migration was added.

These figures come from one computer running the database, the API and the load generator over a local connection. They show that queries are sound, not what the chosen server will do.

## Backup and restore rehearsal

**Passed.** On a throwaway database and temporary folders: backed up, dropped the database, deleted the attachment folder, restored. Complaint, message and attachment rows matched by count and checksum, all file hashes matched, and the application served the restored files. A changed backup file and an accidental overwrite were both refused. Details in [backup and restore](BACKUP-AND-RESTORE.md). No schedule was set up.

## Known problems fixed in this phase

- Wrong passwords on a suspended account were counted but the lock was never applied, so the right password was still confirmed. It now locks and answers like any account.
- Removing a member now unassigns their open complaints, records it and tells the organization's administrators.
- Phone-only menu and Close buttons no longer show at desktop width, and the account menu button passes the scan without an exclusion.
- Forgot-password, recovery and resend-verification now answer before any account lookup or email.

## Other defect found and fixed

The complaint page, notifications and submission receipt read the API's UTC times as the device's local time, so in Lusaka they showed two hours early.

## Remaining gaps

Each needs to be closed or accepted in writing.

1. The OWASP ZAP baseline scan has not been run.
2. Email has not been tested through Mailpit or a production mail account, and notification email is still switched off.
3. Nothing has been tried on a real phone or with a screen reader.
4. No server or provider has been chosen, so production settings, web page security headers and proxy behaviour are untested.
5. Backups are not scheduled, not copied off the machine and not encrypted, and no restore has been rehearsed on a production server.
6. Nothing sends an alert when a background job or backup fails; someone has to read the health screen and logs.
7. Verification, reset and recovery emails wait in memory, so one can be lost if the server is stopped abruptly and the person has to ask again.
8. Only one application server is supported.
9. Uploaded files are not scanned for malware.
10. Platform administrators have no two-factor sign-in.
11. Changing a handler's role, or suspending their account, leaves their open complaints assigned to them; only removing them from the organization unassigns.
12. The real-stack tests are not part of continuous integration and need Windows sign-in to SQL Server.
13. The platform's privacy and terms texts are drafts, and each organization still has to confirm its own wording.
14. Performance has only been measured on the development computer.
15. QuestPDF eligibility depends on who runs the system and must be rechecked for a government body or listed company.
