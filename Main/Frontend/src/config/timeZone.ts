/** Default time zone for displayed times and report date ranges. Override with VITE_DEFAULT_TIME_ZONE at build time. */
export const DEFAULT_TIME_ZONE: string = import.meta.env.VITE_DEFAULT_TIME_ZONE || 'Africa/Lusaka'

/** Short name for labels, such as "Lusaka time". */
export function timeZoneLabel(zone: string = DEFAULT_TIME_ZONE): string {
  return zone === 'UTC' ? 'UTC' : `${(zone.split('/').pop() ?? zone).replace(/_/g, ' ')} time`
}

/** Calendar date (YYYY-MM-DD) of today in the zone, optionally some days earlier. */
export function zoneDate(daysBack = 0, zone: string = DEFAULT_TIME_ZONE, now: Date = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(now)
  const date = new Date(`${parts}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() - daysBack)
  return date.toISOString().slice(0, 10)
}
