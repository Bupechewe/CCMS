import { expect, test } from '@playwright/test'

test('analytics preserves cohort filters in records and exports while handlers see only their own dashboard', async ({ page }) => {
  const date = '2026-11-23'
  const now = date + 'T10:00:00Z'
  const maliciousLabel = '  =2+2'
  const staffCase = { id: 42, subject: 'Access complaint', status: 'Submitted', priority: 'Urgent', submittedAt: now, assignedAt: now }
  const memberships = [
    { id: 1, name: 'Campus Services', slug: 'campus', role: 'Owner' },
    { id: 2, name: 'Facilities', slug: 'facilities', role: 'ComplaintHandler' },
    { id: 3, name: 'Service Desk', slug: 'desk', role: 'OrganizationAdministrator' },
  ]
  const overview = {
    total: 2, open: 1, inProgress: 0, unassigned: 0, overdue: 0, urgent: 1,
    completed: 1, resolved: 1, closed: 0, awaitingReply: 1, newAssignments: 1, asOf: now,
    focus: [staffCase], recent: [],
  }
  const report = {
    organizationId: 1, asOf: now, from: date, to: date, timeZone: 'UTC', definition: 'Selected submissions.',
    totalComplaints: 1, openComplaints: 1, unassignedComplaints: 0, currentlyResolvedComplaints: 0,
    currentlyClosedComplaints: 0, everResolvedComplaints: 0, reopenedComplaints: 0,
    slaPerformance: { response: { compliancePercent: null }, resolution: { compliancePercent: null }, averageHoursToFirstResponse: null },
    resolutionPerformance: { averageHoursToFirstResolution: null, medianHoursToFirstResolution: null },
    dailySubmissionTrend: [{ date, count: 1 }], byStatus: [{ status: 'Submitted', count: 1 }],
    byPriority: [{ priority: 'Urgent', count: 1 }], byDepartment: [{ departmentId: 7, departmentName: maliciousLabel, count: 1, openCount: 1 }],
    byCategory: [{ categoryId: 9, categoryName: 'Access', count: 1 }],
    handlerWorkload: [{ handlerUserId: 4, handlerName: 'Assignment desk', assignedComplaints: 1, currentlyResolved: 0, currentlyClosed: 0 }],
  }
  let handlerReportRequests = 0

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const url = new URL(route.request().url())
    const path = url.pathname
    if (path === '/api/auth/login') return route.fulfill({ json: {
      accessToken: 'analytics-test-session', tokenType: 'Bearer',
      expiresAt: new Date(Date.now() + 300_000).toISOString(),
      user: { id: 15, email: 'operator@example.invalid', fullName: 'Operator' },
    } })
    if (path === '/api/me') return route.fulfill({ json: { memberships } })
    if (path.endsWith('/priority-options')) return route.fulfill({ json: [
      { priority: 'Urgent', label: 'Critical', description: null, displayOrder: 1, isActive: true },
    ] })
    if (path.endsWith('/workspace')) return route.fulfill({ json: overview })
    if (path.endsWith('/workspace/activity')) return route.fulfill({ json: path.includes('/2/') ? [
      { key: 'reply:1', kind: 'ComplainantResponse', occurredAt: now, complaintId: 42, subject: staffCase.subject },
    ] : [
      { key: 'audit:1', kind: 'MembershipInvitationDeliveryFailed', occurredAt: now, complaintId: null, subject: null },
    ] })
    if (path.includes('/2/reports/')) handlerReportRequests++
    if (path.endsWith('/reports/filters')) return route.fulfill({ json: {
      departments: [{ id: 7, name: maliciousLabel }], categories: [{ id: 9, name: 'Access' }],
      handlers: [{ id: 4, name: 'Assignment desk' }], priorities: ['Urgent'], statuses: ['Submitted'],
    } })
    if (path.endsWith('/reports/summary')) return route.fulfill({ json: report })
    if (path.endsWith('/reports/export')) return route.fulfill({ body: 'file', contentType: 'application/octet-stream' })
    if (path.endsWith('/work-queue')) return route.fulfill({ json: {
      items: [staffCase], page: 1, hasMore: false, statuses: ['Submitted'], asOf: now,
    } })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await page.getByLabel('Email address').fill('operator@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('button', { name: 'Campus Services', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Organization overview' })).toBeVisible()
  await expect(page.getByText('Invitation delivery failed')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Action centre' })).toBeVisible()

  const navigation = page.getByRole('navigation', { name: 'Main navigation' })
  await navigation.getByRole('link', { name: 'Analytics', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Complaint analytics' })).toBeVisible()
  await page.getByRole('combobox', { name: 'Department', exact: true }).selectOption('7')
  await page.getByRole('combobox', { name: 'Category', exact: true }).selectOption('9')
  await page.getByRole('combobox', { name: 'Priority', exact: true }).selectOption('Urgent')
  await page.getByRole('combobox', { name: 'Handler', exact: true }).selectOption('4')

  const selectedReport = page.waitForRequest((request) => request.url().includes('/reports/summary?') &&
    new URL(request.url()).searchParams.get('departmentId') === '7')
  await page.getByRole('button', { name: 'Apply filters' }).click()
  const reportValues = new URL((await selectedReport).url()).searchParams
  expect(Object.fromEntries(reportValues)).toMatchObject({
    from: date, to: date, departmentId: '7', categoryId: '9', priority: 'Urgent', handlerId: '4',
  })
  await expect(page.getByText('No measured deadlines')).toHaveCount(2)
  const details = page.getByRole('link', { name: 'Submitted', exact: true })
  await expect(details).toHaveAttribute('href', /departmentId=7.*status=Submitted/)
  const queueRequest = page.waitForRequest((request) => request.url().includes('/work-queue?'))
  await details.click()
  expect(Object.fromEntries(new URL((await queueRequest).url()).searchParams)).toMatchObject({
    from: date, to: date, departmentId: '7', categoryId: '9', priority: 'Urgent', handlerId: '4', status: 'Submitted',
  })
  await expect(page.getByRole('group', { name: 'Filters from analytics' })).toBeVisible()
  await page.goBack()
  await page.getByRole('link', { name: 'Open reports and export' }).click()
  await expect(page.getByRole('heading', { name: 'Complaint reports' })).toBeVisible()
  // The server builds the file, so what matters here is that it is asked for the cohort on screen.
  for (const [label, format] of [['CSV', 'csv'], ['Excel', 'xlsx'], ['PDF', 'pdf']]) {
    const exportRequest = page.waitForRequest((request) => request.url().includes('/reports/export?'))
    const download = page.waitForEvent('download')
    await page.getByRole('button', { name: `Export ${label}` }).click()
    expect(Object.fromEntries(new URL((await exportRequest).url()).searchParams)).toEqual({
      format, from: date, to: date, departmentId: '7', categoryId: '9', priority: 'Urgent', handlerId: '4',
    })
    expect((await download).suggestedFilename()).toBe(`complaint-report-${date}-to-${date}.${format}`)
  }

  await page.locator('#active-organization').selectOption('3')
  await expect(page.getByRole('heading', { name: 'Operations dashboard' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Department workload' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Resolution performance' })).toHaveCount(0)

  await page.locator('#active-organization').selectOption('2')
  await expect(page.getByRole('heading', { name: 'My work dashboard' })).toBeVisible()
  await expect(page.getByText('Complainant replied', { exact: true })).toBeVisible()
  await expect(navigation.getByRole('link', { name: 'Analytics', exact: true })).toHaveCount(0)
  expect(handlerReportRequests).toBe(0)
  const historyRequest = page.waitForRequest((request) => request.url().includes('/2/work-queue?'))
  await navigation.getByRole('link', { name: 'Work history' }).click()
  expect(new URL((await historyRequest).url()).searchParams.get('focus')).toBe('completed')
  await expect(page.getByRole('heading', { name: 'Work history' })).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
})
