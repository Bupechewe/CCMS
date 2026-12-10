import { describe, expect, it } from 'vitest'
import app from '../../app/App.tsx?raw'
import { returnDestination } from './return-destination'

// Redirect-only or error routes are not useful places to return to.
const ignored = new Set(['/access-denied', '/not-found'])

describe('returnDestination', () => {
  it('keeps every signed-in route declared by the application', () => {
    const shell = app.slice(app.indexOf('<Routes key='), app.indexOf('</Routes>'))
    const routes = [...shell.matchAll(/<Route path="([^"*]+)"/g)]
      .map((match) => match[1].replace(':complaintId', '42'))
      .filter((path) => !ignored.has(path))

    expect(routes.length).toBeGreaterThan(10)
    for (const route of routes) expect(returnDestination(route)).toBe(route)
    expect(returnDestination('/reports?from=2026-01-01')).toBe('/reports?from=2026-01-01')
  })

  it('returns a platform administrator to the page they were on', () => {
    for (const route of ['/admin/overview', '/admin/accounts', '/admin/accounts/42', '/admin/organizations/7', '/admin/audit?userId=3'])
      expect(returnDestination(route)).toBe(route)
  })

  it.each(['https://example.com', '//example.com', '/\\example.com', '/settings/../login', '/unknown', undefined])(
    'sends %s to the dashboard', (value) => {
      expect(returnDestination(value)).toBe('/dashboard')
    })
})
