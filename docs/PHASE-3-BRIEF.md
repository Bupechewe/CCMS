# Phase 3 brief: Screen redesign

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

Same project after Phase 2. Build the approved demo in full. If anything is deliberately left out or changed, say so up front.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.

## Layout to build

- Navigation grouped under Work, My complaints, Insights and Settings, each with an icon. Account and sign-out in a top-right menu with a notification bell and unread count.
- One navy header style on signed-in pages. Public and sign-in pages share the colours and controls.
- Complaint details: status, priority, deadline and assignee at the top. Conversation, files and history on the left, actions on the right. Phones stack summary, actions, then conversation.
- Phones: a Filters button on the queue, two-column dashboard figures, member cards instead of a wide table.
- Settings: one set of tabs for setup, profile, intake and members, priorities, configuration and workflows.

## Scope

1. Rebuild navigation, the account menu and Settings tabs.
2. Redesign complaint details, dashboards and the queue.
3. Apply the design to public, sign-in, tracking, My complaints, notification, configuration, analytics, report, setup and error screens.
4. Members as cards on phones, other wide tables fit to small screens.
5. Keep submit buttons usable, then show missing fields and focus the first one.
6. Shorten displayed references and add a Copy button.
7. Give each page its own browser title.
8. Use Africa/Lusaka as the configurable default time zone for times and report date ranges, including backend date boundaries. Tests use the Lusaka date, not the UTC date.

## Gate

Screens match the approved demo at desktop and 360 px widths. Result: 229 backend, 23 Vitest and 20 Playwright tests pass.
