# Phase 1b brief: Folder structure

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

Same project after Phase 1a. Standard layout (D21): a Main folder holds Backend and Frontend, and docs stay at the project root.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.
- Each step is a separate change. Build, lint and every test give the same results before and after, and no URL or response changes.

## Scope

1. **Move folders only.** Create Main/Backend and Main/Frontend. Move the API, tests and web projects with git mv so history stays. Rename projects to the standard names. Update the solution, project references, CI paths and scripts.
2. **Controllers.** Split the roughly 2,200-line Program.cs into controller classes grouped by area, keeping every URL, response and rule. Program.cs keeps only start-up and the documented middleware order.
3. **Four layers.** Api (controllers, middleware, policies, thin job wrappers), Application (services, interfaces, DTOs, validators, mappings, exceptions), Domain (entities only), Infrastructure (database context, migrations, email, logging, health checks, jobs). Application and Domain never reference Infrastructure or the web framework.
4. Split the roughly 8,000-line test file by area into the standard folders.
5. Move the frontend into src folders: api, app, features, components, pages, hooks, styles and assets.
6. Confirm before removing stray backup, recovery and SQL files. Move the demo PDF out of the API folder.

## Result

229 backend tests, lint, build and 13 Vitest tests pass.
