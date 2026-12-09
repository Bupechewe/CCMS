# CCMS Frontend

The React web app for CCMS: the public complaint portal and tracking pages, and the workspace for organization staff.

## Stack

React 19, TypeScript, Vite, Tailwind CSS, TanStack Query, React Router, React Hook Form with Zod.

## Commands

```powershell
npm install         # install dependencies
npm run dev         # start the dev server at http://localhost:5173
npm run build       # type-check and build to dist/
npm run lint        # ESLint
npm test            # unit tests (Vitest)
npm run test:e2e    # browser tests against a stand-in API (run `npx playwright install chromium` once first)
npm run test:real   # browser journeys against the real API and a throwaway database
```

## API connection

During development, Vite forwards `/api` requests to the API at `http://localhost:5147` (see `vite.config.ts`). Start the API first, as described in the [main README](../../README.md).

## Folders

| Folder | Contents |
|---|---|
| `src/api` | API client functions |
| `src/app` | App entry (`main.tsx`), routes (`App.tsx`) and app-wide providers |
| `src/assets` | Images and other static assets used by the code |
| `src/components` | Shared components (`ui` holds the basic controls) |
| `src/config` | Small fixed configuration values |
| `src/features` | Feature logic that is not a page or a shared component (sign-in redirects) |
| `src/hooks` | Shared hooks |
| `src/pages` | One component per page |
| `src/stores` | App-wide state: signed-in user (`auth`) and active organization (`organizations`) |
| `src/styles` | Global styles |
| `src/test` | Test setup |
| `e2e` | Playwright browser tests with a stand-in API |
| `e2e-real` | Journeys against the real stack. `stack.mjs` creates and removes a throwaway database and starts the API |
