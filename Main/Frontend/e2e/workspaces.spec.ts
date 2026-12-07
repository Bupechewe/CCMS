import { expect, test } from '@playwright/test'

const now = '2026-11-23T10:00:00Z'
const tenantList = [
  { id: 1, name: 'Campus Services', slug: 'campus', role: 'Owner' },
  { id: 2, name: 'Facilities', slug: 'facilities', role: 'ComplaintHandler' },
  { id: 4, name: 'Service Desk', slug: 'desk', role: 'Admin' },
  { id: 3, name: 'Community Services', slug: 'community', role: 'Complainant', allowRegisteredSubmissions: true },
]
const plans = (subject: string) => ({
  total: 1, open: 1, inProgress: 0, unassigned: 0, overdue: 1, urgent: 1, completed: 0, awaitingReply: 1, newAssignments: 1, asOf: now,
  focus: [{ id: 42, subject, status: 'Submitted', priority: 'Urgent', submittedAt: now, assignedAt: now, nextDueAt: now, assignedTo: 'A handler' }],
  recent: [],
})
const submitted = {
  id: 7, reference: 'CMP-00000000000000000000000000000007', subject: 'My public submission',
  status: 'Submitted', organization: 'Community Services', submittedAt: now, lastPublicReplyAt: null,
}
const report = {
  from: '2026-11-22', to: '2026-11-23',
  dailySubmissionTrend: [{ date: '2026-11-22', count: 1 }, { date: '2026-11-23', count: 2 }],
  slaPerformance: { resolution: { compliancePercent: 75 } },
  resolutionPerformance: { averageHoursToFirstResolution: 26.2 },
  byStatus: [{ status: 'Submitted', count: 2 }],
  byPriority: [{ priority: 'Urgent', count: 1 }],
  byDepartment: [{ departmentName: 'Support', count: 2 }],
  byCategory: [{ categoryName: 'Service', count: 2 }],
}

test('dashboards and queue links follow the active role and discard a late organization response', async ({ page }) => {
  let ownerRequests = 0
  let releaseOwnerResponse = () => {}
  const delayedOwnerResponse = new Promise<void>((resolve) => { releaseOwnerResponse = resolve })
  let completeOwnerResponse = () => {}
  const ownerResponseFinished = new Promise<void>((resolve) => { completeOwnerResponse = resolve })

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const url = new URL(route.request().url())
    const path = url.pathname
    if (path === '/api/auth/login') {
      await route.fulfill({ json: {
        accessToken: 'workspace-test-session', tokenType: 'Bearer',
        expiresAt: new Date(Date.now() + 300_000).toISOString(),
        user: { id: 1, email: 'operator@example.invalid', fullName: 'Operator' },
      } })
      return
    }
    if (path === '/api/me') {
      await route.fulfill({ json: { memberships: tenantList } })
      return
    }
    if (path === '/api/organizations/1/workspace') {
      ownerRequests++
      if (ownerRequests > 1) {
        await delayedOwnerResponse
        // The old request may be cancelled as the new tenant mounts.
        await route.fulfill({ json: plans('Stale case from Campus Services') }).catch(() => {})
        completeOwnerResponse()
      } else {
        await route.fulfill({ json: plans('Campus SLA case') })
      }
      return
    }
    if (path === '/api/organizations/1/reports/summary' || path === '/api/organizations/4/reports/summary') {
      await route.fulfill({ json: report })
      return
    }
    if (path === '/api/organizations/4/workspace') {
      await route.fulfill({ json: plans('Service desk case') })
      return
    }
    if (path === '/api/organizations/2/workspace') {
      await route.fulfill({ json: plans('Assigned elevator case') })
      return
    }
    if (path === '/api/organizations/2/work-queue') {
      expect(url.searchParams.get('focus')).toBe('overdue')
      expect(url.searchParams.get('sort')).toBe('due')
      await route.fulfill({ json: {
        items: plans('Assigned elevator case').focus, page: 1, hasMore: false, statuses: ['Submitted'], asOf: now,
      } })
      return
    }
    if (path === '/api/me/complaints') {
      await route.fulfill({ json: {
        total: 1, resolved: 0, closed: 0, awaitingReply: 1, recentReplies: [], items: [submitted], page: 1, hasMore: false,
      } })
      return
    }
    await route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await page.getByLabel('Email address').fill('operator@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Choose an organization' })).toBeVisible()
  expect(ownerRequests).toBe(0)
  await page.getByRole('button', { name: 'Campus Services', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Organization overview' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Resolution performance' })).toBeVisible()
  await page.getByText('View daily counts').click()
  await expect(page.getByRole('columnheader', { name: 'Date (Lusaka time)' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Campus SLA case' })).toBeVisible()
  await page.getByRole('button', { name: 'Refresh', exact: true }).click()
  await expect.poll(() => ownerRequests).toBeGreaterThan(1)

  await page.locator('#active-organization').selectOption('2')
  await expect(page.getByRole('heading', { name: 'My work dashboard' })).toBeVisible()
  releaseOwnerResponse()
  await ownerResponseFinished
  await expect(page.getByRole('link', { name: 'Assigned elevator case' })).toBeVisible()
  await expect(page.getByText('Stale case from Campus Services')).toHaveCount(0)
  await expect(page.getByRole('navigation', { name: 'Main navigation' }).getByRole('link', { name: 'Reports' })).toHaveCount(0)

  await page.getByRole('link', { name: '1 overdue', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Assigned complaints' })).toBeVisible()
  await expect(page.getByLabel('Queue', { exact: true })).toHaveValue('overdue')
  await expect(page.getByRole('link', { name: 'Assigned elevator case' })).toHaveAttribute('href', '/complaints/42')

  await page.locator('#active-organization').selectOption('3')
  await expect(page.getByRole('heading', { name: 'My complaint dashboard' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Recent public replies' })).toBeVisible()
  await page.getByRole('link', { name: 'View my complaints' }).click()
  await expect(page.getByRole('link', { name: 'My public submission' })).toHaveAttribute(
    'href', '/public/complaints/' + submitted.reference + '/track?mode=registered',
  )

  await page.locator('#active-organization').selectOption('4')
  await expect(page.getByRole('heading', { name: 'Operations dashboard' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Department workload' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Service desk case' })).toBeVisible()

  await page.setViewportSize({ width: 390, height: 844 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await page.getByRole('button', { name: 'Open navigation' }).click()
  await expect(page.getByRole('navigation', { name: 'Main navigation' })).toBeVisible()
})
