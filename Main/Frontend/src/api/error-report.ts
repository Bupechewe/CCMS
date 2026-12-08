import { randomId } from './random-id'

const maximumReports = 5
const reported = new Set<string>()

/** Removes anything that could identify a person or grant access before the text leaves the browser. */
export function scrubMessage(text: string): string {
  return text
    .replace(/[?#]\S*/g, '')
    .replace(/[^\s@'"<>()]+@[^\s@'"<>()]+\.[^\s@'"<>()]+/g, '[email]')
    .replace(/\bCMP-[A-Za-z0-9]+/gi, '[reference]')
    .replace(/[A-Za-z0-9_\-.+=]{24,}/g, '[value]')
    .replace(/\d{6,}/g, '[number]')
    .slice(0, 500)
}

/** The page's path without identifiers. The query and fragment are never included. */
export function scrubRoute(pathname: string): string {
  return pathname.split('/')
    .map((part) => /^\d+$/.test(part) ? ':id' : /^cmp-/i.test(part) ? ':reference' : part.length > 40 ? ':value' : part)
    .join('/')
    .slice(0, 200)
}

/**
 * Tells the API that something broke in the browser and returns the reference to show the user.
 * Only a scrubbed message, the route, the build and the reference are sent. A failure to report is ignored.
 */
export function reportClientError(error: unknown, reference: string = randomId()): string {
  const raw = error instanceof Error ? `${error.name}: ${error.message}` : typeof error === 'string' ? error : 'Unknown error'
  const message = scrubMessage(raw)
  // A loop of the same failure must not flood the server.
  if (reported.has(message) || reported.size >= maximumReports) return reference
  reported.add(message)

  const base = import.meta.env.VITE_API_BASE_URL?.trim() || '/api'
  try {
    void fetch(`${base}/client-errors`, {
      method: 'POST',
      keepalive: true,
      credentials: 'omit',
      headers: { 'Content-Type': 'application/json', 'X-Correlation-ID': reference },
      body: JSON.stringify({
        message,
        route: scrubRoute(window.location.pathname),
        build: import.meta.env.VITE_BUILD_ID || import.meta.env.MODE,
        correlationId: reference,
      }),
    }).catch(() => undefined)
  } catch {
    // Reporting is best effort.
  }
  return reference
}
