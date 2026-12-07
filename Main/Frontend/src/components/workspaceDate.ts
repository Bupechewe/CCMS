import { DEFAULT_TIME_ZONE } from '../config/timeZone'

export function parseWorkspaceDate(value: string) {
  return new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(value) ? value : value + 'Z')
}

export function formatWorkspaceDate(value: string | null, withTime = false) {
  if (!value) return '—'
  const date = parseWorkspaceDate(value)
  if (Number.isNaN(date.getTime())) return 'Date unavailable'
  return new Intl.DateTimeFormat(undefined, {
    dateStyle: 'medium',
    timeStyle: withTime ? 'short' : undefined,
    timeZone: DEFAULT_TIME_ZONE,
  }).format(date)
}
