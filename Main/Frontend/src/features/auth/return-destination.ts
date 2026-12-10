import { entryDestination } from './entry-continuation'

// Every signed-in route declared in App.tsx. Add new routes here so sign-in returns to them.
const workspaceRoute = new RegExp('^/(' + [
  'dashboard', 'account', 'my-complaints', 'complaints(?:/\\d+)?', 'work-history', 'analytics',
  'notifications', 'reports', 'organizations/new',
  'settings(?:/(?:profile|priorities|setup|configuration|workflows|legal))?',
  'admin/(?:overview|accounts(?:/\\d+)?|organizations(?:/\\d+)?|admins|audit|health|account)',
].join('|') + ')(?:\\?[^#]*)?$')

const publicRoute =
  /^\/public\/(organizations\/[a-z0-9-]+|complaints\/CMP-[a-f0-9]+\/track\?mode=registered)$/i

/** Only known same-application paths are followed after sign-in; anything else goes to the dashboard. */
export function returnDestination(value: unknown): string {
  return typeof value === 'string' &&
    (entryDestination(value) || publicRoute.test(value) || workspaceRoute.test(value))
    ? value : '/dashboard'
}
