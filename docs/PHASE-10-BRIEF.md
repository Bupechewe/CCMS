# Phase 10 brief: Admin side panel, admin overview and richer landing page

Read this whole file first. Then read `Main/Frontend/src/features/admin/AdminShell.tsx`, `Main/Frontend/src/app/App.tsx` (the organization workspace's side panel and phone drawer), `Main/Frontend/src/pages/PublicEntryPages.tsx` (`PublicLandingPage`), `Main/Backend/ComplaintManagement.Api/Controllers/PlatformAdminController.cs`, and the `PlatformAdmin*` services.

## Project

CCMS is a multi-tenant complaint management system. Backend: .NET 11, EF Core 11, SQL Server Express (`Main/Backend`). Frontend: React 19, Vite, TypeScript, Tailwind 4 (`Main/Frontend`). Phases 0 to 9 are done and merged. This is a small follow-up phase, with no release-gate work.

## Rules

- Do not run any git command that changes anything. The owner makes every commit, push and pull request. Reading commands such as `git status` and `git diff` are fine. No attribution lines anywhere.
- Latest stable package versions that work together. Add no new package unless it is truly needed.
- No purple, no gold or glossy colours, no coloured left-edge strips (this includes the active item in the side panel; show the active item with a tinted background, not a strip). Light theme only. Use the existing palette: navy #173B57, deep blue #175B83, blue #2878A8 with tint #EAF3F9, teal #25856B, amber #D99A35, red #991B1B, page #F5F7FA and white.
- Reuse the shared components in `src/components/ui` (Card, Badge, Skeleton, EmptyState, Message, Menu, ErrorReference, toasts). Motion must be smooth, never an abrupt switch, and it must respect reduced motion. Inputs at least 16 px, touch targets at least 44 px.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- The platform administrator must never see complaint content. The new overview endpoint returns counts and metadata only. Never return, log or display complaint titles, descriptions, messages, or complainant details.
- Never touch the owner's real development database. Use throwaway databases for tests.
- Run the backend tests after the backend change and the frontend checks after the frontend change. Fix failures before moving on.
- If a choice is genuinely the owner's, pick the safest default, record it under "Decisions for the owner" and carry on.
- Do not edit the Docs artifact. You may update `docs/IMPLEMENTATION-PLAN.md` only to add a Phase 10 section and status row once the work is done and tested.

## Scope

### 1. Admin side panel

Replace the header tabs in `AdminShell.tsx` with a side panel.

- Desktop: a fixed panel on the left with an icon and label for each item: Overview, Accounts, Organizations, Administrators, Audit, Health, My account. The title "CCMS platform administration" sits at the top. The signed-in name, "Platform administrator" and Sign out sit at the bottom. The active item shows a tinted background and bold label, with no left strip.
- Phones (below the `lg` breakpoint): the panel becomes a drawer opened from a menu button in a slim top bar. Slide in with the backdrop fading (about 220 ms). It takes focus when it opens, closes with Escape, on a click of the backdrop and after choosing an item, and returns focus to the menu button. When closed it is not reachable by keyboard or a screen reader. Use the same approach and classes as the organization workspace drawer in `App.tsx`, and check the CSS layer order so phone-only buttons never show at desktop width (a Phase 9 bug that was fixed; keep it fixed and keep its test passing).
- Keep the skip link, the page transitions, the error boundary and the footer legal links. Keep the account menu behaviour (Account, Sign out of all devices with the existing confirmation).
- The shell must still never load organization or complaint data.

### 2. Admin overview page

- New route `/admin/overview`, and make it the default for `/admin` (instead of Accounts). Redirect `/account` to `/admin/account` as today.
- Content, using shared components and skeletons while loading, an empty state where relevant and the error reference on failure:
  - Cards: total accounts, active accounts, suspended accounts, total organizations, suspended organizations, platform administrators.
  - A health summary taken from the existing health endpoint (database, email delivery, background jobs), each with a Badge, and a link to the Health page.
  - Recent admin actions: the last ten entries from the existing platform audit, with who, what, when and the reason, and a link to the Audit page.
  - Quick links to Accounts and Organizations.
- Backend: add `GET /api/admin/overview` to `PlatformAdminController`, platform-admin only like its neighbours, returning only the counts above. Put the logic in an Application service with the same result type as the others. Add Swagger summary, response type and access note. Keep the first-use checklist where it is today (on the default admin page), now on the overview.
- Counts must use efficient queries (no loading entities), and must not read complaint tables.

### 3. Landing page

Rework `PublicLandingPage` so it feels complete and not plain, keeping the two existing entry cards (for organizations, for complainants) and their links.

- A stronger hero: a short headline, one supporting sentence, two clear actions (Create an organization, Submit a complaint) and a smaller link to Track a complaint. Add a simple, original illustration or product preview made with HTML, CSS or inline SVG in the app palette (for example a mock complaint card with a status badge and timeline). Do not use any external image, brand logo or real person's photo.
- **How it works:** three or four short steps, from submitting a complaint to follow-up and resolution.
- **Who it's for:** separate blocks for complainants, organizations and handlers, each with one clear action or description.
- **Feature highlights:** a grid with icons (lucide-react) for anonymous reporting, tracking with a private credential, deadlines and escalation, notifications, and reports with exports.
- **Privacy and trust:** each organization's data is kept separate, what anonymous means, tracking credentials stay private, platform administrators cannot read complaint content. Link to the privacy and terms pages. Do not claim any certification or guarantee that is not true.
- A closing call to action, then the footer with `LegalLinks`.
- Smooth entrance motion (fade with a short upward move, staggered lightly), switched off for reduced motion. Responsive from 360 px up, with no horizontal scroll. Keep the page title and a good meta description.
- Write plain, honest wording. No made-up statistics, customer names or testimonials.

## Tests

Keep every existing test passing and add:

- Backend: the overview endpoint returns the right counts for a seeded set of accounts and organizations (active, suspended, administrators); it is refused for a normal user, an organization owner and an anonymous caller; and a test proving the response and the service never touch complaint data.
- Frontend unit tests: the side panel items and active state, the drawer opening, closing (Escape, backdrop, item), focus return and that it is hidden from keyboard when closed, the overview page loading, empty and error states, and the landing page sections and links.
- Update existing tests and the real-stack and stand-in Playwright tests that expect the old header tabs or the old default admin route. Add Playwright coverage for: the admin default route opening the overview, navigation through the side panel on desktop, the phone drawer at 360 px, and the landing page at desktop and 360 px with no horizontal scroll.
- Run the accessibility scan on the admin area and the landing page at both widths, plus a keyboard-only pass of the drawer. Fix findings.
- Keep `design-rules.test.ts` passing (no purple, no side strips).

Commands:

- Backend, from `Main/Backend`:
  ```powershell
  $env:CCMS_TEST_SQLSERVER = ".\SQLEXPRESS"
  dotnet restore
  dotnet build -c Release --no-restore
  dotnet test -c Release --no-build
  ```
- Frontend, from `Main/Frontend` (one command at a time, from a path starting with a capital `C:\`):
  ```powershell
  npm run lint
  npm run build
  npm run test
  npx playwright test
  npm run test:real
  ```
- Tests that assert dates use the Africa/Lusaka reporting zone (UTC+2).
- No migration is expected. If you find one is needed, stop and say why.

## Stop state

Stop when everything builds and all tests pass, with changes uncommitted. Do not start any other work.

## Final report

1. What changed per item, in one or two lines each.
2. Migrations added (expect none).
3. Test results (counts) for backend, frontend unit, stand-in Playwright and real-stack. Say what you could not verify.
4. Anything left out or changed from this brief, and why.
5. Decisions for the owner.
6. Files the owner should look at first.
