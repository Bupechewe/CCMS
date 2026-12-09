# Phase 1a brief: Upgrade to .NET 11

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

Same project, starting from a passing run on .NET 10 on the owner's machine with the database backed up. That run is the baseline to compare against.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.

## Scope

1. Install the latest stable .NET 11 SDK (released 10 November 2026) and use the same one in CI.
2. Change the target version of the API and test projects to .NET 11. Update the packages that follow it, including EF Core 11, to their latest stable versions.
3. Check that the test database tooling, the mail library and SkiaSharp support .NET 11 before relying on them.
4. Fix build errors and warnings the upgrade causes. Read the release notes for behaviour changes that tests may not catch.
5. Run existing migrations against a copy of the database and confirm that no new migration is needed, or that a new one is reviewed.
6. Run the dependency vulnerability audit again.

## Gate

Build and every test give the same results as the .NET 10 baseline. Startup, sign-in and a complaint round trip work against SQL Server. This is its own change so any break is the upgrade's and not the folder moves'.
