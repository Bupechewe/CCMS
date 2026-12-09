# Phase 1 brief: Baseline and urgent fixes (Phases 0 and 1)

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

CCMS is a multi-tenant complaint management system. Backend: ASP.NET Core with EF Core and SQL Server (then on .NET 10). Frontend: React, Vite, TypeScript, Tailwind. The code had been reviewed by reading it and by viewing the frontend with made-up data. It had not been run against its real backend.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.

## Scope

**Phase 0, baseline**
1. Run the build, lint, backend, Vitest and Playwright tests and record existing failures. Backend database tests move to a SQL Server Express test database.
2. Check packages against their latest releases, update them, run vulnerability audits and retest.
3. Add continuous integration for build, tests, lint and dependency audits.
4. Make a sample-data demo for desktop and phone (sign-in, dashboard, queue, complaint details, Settings, public form and animations) for the owner to approve before the redesign.

**Phase 1, urgent fixes (each with a test)**
1. Remove metadata from new photo uploads, keeping the correct orientation (SkiaSharp, after confirming its licence and rotation handling). Clean stored photos and update saved size and hash. Review identifying file names and PDF metadata, especially on anonymous complaints.
2. Wrong-password sign-ins reveal nothing about unverified accounts. Registration returns the same response for new and existing emails.
3. A retention value of 0, or a removed setting, turns its job off. Safe defaults, configurable schedules, enabled cleanup runs at startup, each run is logged with counts, deletions and skips are audited.
4. Remove the unused unpaged complaint list, or paginate it.
5. Fix icons overlapping typed text, show the Owner correctly, remove invalid actions and test that the server rejects them.
6. Keep all valid destinations after sign-in. Load all public categories and departments beyond the first 50.
7. The phone menu takes focus, closes with Escape and returns focus.

## Stop state

Everything builds, all tests pass, changes uncommitted. Back up the database and attachment files before any data clean-up.

## Final report

What changed per item, migrations, test results, decisions for the owner, files to look at first.
