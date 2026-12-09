# Phase 2 brief: Design system

> Written afterwards for the record. Phases 0 to 4 were run from the implementation plan and chat instructions before the brief files were adopted. This brief is rebuilt from `IMPLEMENTATION-PLAN.md` and uses the same layout as the Phase 5 to 9 briefs.

## Project

Same project. Decisions: D1 no "Built by" footer, D3 keep Tailwind with shared tokens, D4 no Zustand (React context and TanStack Query), D6 CSS and View Transitions for animation.

## Rules

- The owner makes every Git commit, push and pull request. No attribution lines anywhere.
- Latest stable package versions that work together.
- No purple, no coloured left-edge strips, no gold or glossy colours. Light theme only.
- Do not cite any CLAUDE.md file inside project documents. State decisions as plain decisions.
- Move one step at a time, with the build and tests passing before the next.
- If a choice is genuinely the owner's, pick the safest default, record it for the owner and carry on.

## Palette

Navy #173B57 (buttons, headings, headers), deep blue #175B83 (links), blue #2878A8 with tint #EAF3F9 (focus, charts, active), teal #25856B (success), amber #D99A35 (warning), red #991B1B (error and destructive), page #F5F7FA and white cards.

## Scope

1. Define tokens for colour, type, spacing, corners, shadows and motion. Light only, with colours as tokens so a dark theme can come later.
2. Build shared Button, fields, Card, headers, Badge, Message, Tabs, Menu and centred ConfirmProvider dialogs in src/components/ui.
3. Replace every indigo class and hex value, including template assets. Remove coloured left-edge strips (the thin timeline connector stays).
4. Bundle the Inter font. Apply control sizes (inputs at least 16 px, touch targets at least 44 px) and fix disabled-button cursors.
5. Replace browser pop-ups. Confirm sign-out and other sensitive actions, and say that sign-out affects all devices.
6. Leave out the CrispinIT Labs footer credit.
7. Add the guard test design-rules.test.ts that fails if purple or side strips return.

## Gate

No purple or side strips remain. Keyboard and contrast checks pass. Existing screens use the new tokens and move to the shared components in Phase 3.
