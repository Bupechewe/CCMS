# Phase 4 brief: Animation and feedback

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

Same project after Phase 3. Animation never delays an action and is switched off for people who ask their device to reduce motion, including on public pages. No abrupt switches on theme, sign-in, create-account or sign-out.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.

## Motion to build

Page changes: fade with a short upward move, 180 ms. Sign-in, account creation and sign-out: cross-fade, 250 ms. Phone menu: slide with a fading backdrop, 220 ms. Dialogs and dropdown menus: fade with slight scaling, 160 ms. Tabs, filters and expandable areas: smooth indicator and expand or collapse, 200 ms. Messages: slide in and fade out, 200 ms. Loading: skeleton shimmer and busy button labels. Charts, counts and new items: one short entrance or highlight, up to 400 ms.

## Scope

1. Add the transitions and reduced-motion behaviour.
2. Skeletons for lists, tables, dashboards and reports.
3. Busy states and success messages, and prevention of double clicks.
4. Empty states with a suitable next action where the role allows it.
5. Separate network, access and server errors (failureKind, failureMessage, canRetry), with a Retry button where useful.
6. An error boundary, handlers for unhandled errors, and clear not-found, access-denied, server-error and session-expired screens.

## Gate

Transitions are smooth on a phone and reduced motion works.
