# Phase 5 brief: Backend foundations

Read this whole file first. Then read `docs/IMPLEMENTATION-PLAN.md` (the Phase 5 section, decisions D2, D13 and D21, and the Phase 1c notes on the service layer).

## Project

CCMS is a multi-tenant complaint management system.

- Backend: .NET 11, EF Core 11, SQL Server Express. Folder `Main/Backend`, with Api, Application, Domain and Infrastructure projects plus `ComplaintManagement.Tests`.
- Frontend: React 19, Vite, TypeScript, Tailwind 4. Folder `Main/Frontend`.
- Phases 0 to 4 are done and merged. Controllers are thin and call Application services that return a framework-free result type. The Auth, Account and Health controllers stay controllers because they are bound to identity.

## Rules

- Do not run any git command that changes anything. The owner makes every commit, push and pull request. Reading commands such as `git status` and `git diff` are fine.
- Never add attribution lines (Co-Authored-By, session links) to anything.
- Use the latest stable package versions that work together. Check each package before adding it.
- No purple anywhere in the interface. No coloured left-edge strips.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Never log or return secrets, tokens, passwords, connection strings, cookies or personal data in logs, error bodies or frontend error reports.
- Move one feature at a time. Run the backend tests after each feature and fix failures before starting the next.
- If a choice is genuinely the owner's (a hosting provider, a retention period, a user-visible wording that changes meaning), do not guess. Pick the safest configurable default, record it under "Decisions for the owner" in your final report, and carry on.
- Do not edit the Docs artifact. You may edit `docs/IMPLEMENTATION-PLAN.md` only to tick a Phase 5 checklist item once it is truly done and tested.

## Scope

Decision D2 (Minimal APIs in one project) is treated as already satisfied. The project uses controllers (D21). Do not convert anything to Minimal APIs. Apply the intent only: keep `Program.cs` small by moving service registration and pipeline setup into focused extension methods or feature files.

Do these items, in this order.

1. **Program.cs structure.** Split registration and pipeline setup into small extension files (logging, errors, health, security, rate limiting, data protection, Swagger). Behaviour stays the same.
2. **Logging.** Add Serilog with rolling file output (path and retention configurable, sensible defaults, no files committed to Git). Add a request correlation ID: accept a safe incoming `X-Correlation-ID` or create one, put it on the log scope and on the response header. Never log request bodies, tokens or secrets. Add a small scrubbed frontend error report endpoint (rate limited, size limited, accepts only message, route, build and correlation ID; stores nothing beyond the log). Wire the frontend error boundary and the unhandled-error handler (`ToastProvider`) to send it.
3. **Errors.** One consistent error response shape (ProblemDetails style) with a stable `code`, a plain message, field errors where relevant and an `errorReference` (the correlation ID). Add custom exceptions, FluentValidation for request models, and separate mappers (entity to response) so controllers stay thin. Keep every existing route, status code and success body unchanged. Existing tests must still pass. Show the error reference on the frontend where an error is displayed (`WorkspaceError`, `ErrorPage`, toasts for server errors), in a small "Reference: …" line.
4. **Health.** The main health check tests the database. Other dependencies (email settings present, storage path writable) are checked, but the public response says only healthy or unhealthy. Details go to logs.
5. **Protection.** Security headers (content type options, frame options, referrer policy, permissions policy, a content security policy suitable for the Vite build and the API docs page), HSTS in production only, response compression, and database command timeouts. Check compression safety: do not compress responses that carry secrets over HTTPS in a way that enables BREACH-style leaks. Tokens must not be reflected in compressed bodies together with attacker-controlled input, so exclude those endpoints from compression and note why in a comment.
6. **Hosting readiness (D13 is not settled).** Make trusted proxy headers configurable (known proxies or networks from configuration, off by default) so rate limits see the real client address. Persist Data Protection keys in a configurable location (a folder or the database) so encryption keys survive redeployments. Document the settings in `docs/` in plain language.
7. **Retry safety.** Prevent duplicate complaints, messages and uploads when a request is retried. Use an `Idempotency-Key` header from the client (the frontend sends a fresh key per submit attempt and reuses it on retry) with a small table recording key, user or anonymous scope, request hash and stored result for a limited time. Same key and same body returns the stored result. Same key and a different body is a conflict. This needs a reviewed EF migration.
8. **Auditing.** Audit SLA policy changes, successful and failed sign-ins, sign-outs and lockouts (who, what, when, from where, never passwords or tokens). Log lockouts as warnings. Add a migration only if a new table is needed, and review it.
9. **Cleanup.** Find own-complaint code that is confirmed unused (no references in the backend, frontend or tests) and remove it. If you are not certain, leave it and list it in your report.
10. **Swagger.** Add summaries, response types and access notes (who may call each endpoint) to the controllers. Check whether both API document packages are needed, and remove one if it is redundant.

## Tests

- Keep all 229 existing backend tests passing. Add tests for each new behaviour: error shape and reference, correlation ID, health, idempotent retry (same key, different body, expiry), audit records, proxy header handling and compression exclusions.
- Backend, from `Main/Backend`:
  ```powershell
  $env:CCMS_TEST_SQLSERVER = ".\SQLEXPRESS"
  dotnet restore
  dotnet build -c Release --no-restore
  dotnet test -c Release --no-build
  ```
- Frontend, from `Main/Frontend`:
  ```powershell
  npm run lint
  npm run build
  npm run test
  npx playwright test
  ```
- Tests that assert dates use the Africa/Lusaka reporting zone (UTC+2). Do not use the UTC date for "today".
- Check the key endpoints in Swagger against SQL Server: sign-in, submit complaint (with a retry), complaint list, one report, health.

## Stop state

Stop when everything builds and every test passes, with all changes left uncommitted in the working tree. Do not start Phase 6.

## Final report

Finish with a short report in this order:

1. What changed, per item, in one or two lines each.
2. Migrations added, and what each does.
3. Test results (counts) for backend, frontend unit and Playwright.
4. Anything you left out or changed from this brief, and why.
5. Decisions for the owner.
6. Files the owner should look at first.
