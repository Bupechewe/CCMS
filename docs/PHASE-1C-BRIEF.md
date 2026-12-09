# Phase 1c brief: Test framework and service layer

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

Same project after Phase 1b, merged with 229 backend tests passing. Two parts, each its own branch.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.

## Part 1, xUnit v3

1. Check xUnit v3 supports .NET 11 and note its current stable version.
2. Replace the xunit package with xunit.v3 and make the test project an executable.
3. Move IntegrationTestBase and SqlServerFixture to the ValueTask lifecycle.
4. Recheck test.runsettings, the CI test step and dotnet test.

Gate: the same 229 tests pass locally and in CI, checking the same things. Result: xunit.v3 4.0.4, classic runner.

## Part 2, service layer

1. Move controller logic into Application services, area by area: memberships and invitations, complaints, attachments, activity, intake, communication, reporting and organization configuration.
2. A controller keeps only HTTP work: read the request, call a service, map the result to a status code. Services return a framework-free result type.
3. Routes, status codes and JSON bodies are unchanged.
4. Auth, Account and Health stay controllers because they are bound to identity and the HTTP pipeline.

Gate: after each area the existing tests pass unchanged and the build is clean. Delivered as one branch and one merge. Phase 5 builds on these services.
