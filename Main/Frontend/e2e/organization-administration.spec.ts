import { expect, test } from '@playwright/test'

test('profile and priority configuration reach the public portal and handler without crossing organizations', async ({ page }) => {
  const now = '2026-11-23T10:00:00Z'
  let profile = { name: 'Campus Services', slug: 'campus', description: null, website: null, publicContactEmail: null }
  let options = ['Low', 'Normal', 'High', 'Urgent'].map((priority, index) => ({
    priority, label: priority, description: null as string | null, displayOrder: index + 1, isActive: true,
  }))
  let owner = true
  let casePriority = 'Normal'

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: {
      accessToken: 'administration-test-session', tokenType: 'Bearer',
      expiresAt: new Date(Date.now() + 300_000).toISOString(),
      user: { id: 1, email: 'operator@example.invalid', fullName: 'Operator' },
    } })
    if (path === '/api/me') return route.fulfill({ json: { memberships: [
      { id: 1, name: profile.name, slug: 'campus', role: owner ? 'Owner' : 'ComplaintHandler', allowRegisteredSubmissions: true },
      { id: 2, name: 'Facilities', slug: 'facilities', role: 'Owner' },
    ].sort((left, right) => left.name.localeCompare(right.name)) } })
    if (path === '/api/organizations/1/profile') {
      if (request.method() === 'PUT') profile = { ...profile, ...request.postDataJSON() }
      return route.fulfill({ json: profile })
    }
    if (path === '/api/organizations/1/priority-options') {
      if (request.method() === 'PUT') {
        options = (request.postDataJSON() as typeof options).sort((left, right) => left.displayOrder - right.displayOrder)
        expect(options[0].priority).toBe('High')
        expect(options.find((option) => option.priority === 'Low')?.isActive).toBe(false)
      }
      return route.fulfill({ json: options })
    }
    if (path === '/api/organizations/2/priority-options') return route.fulfill({ json: [
      { priority: 'Low', label: 'Facilities routine', description: null, displayOrder: 1, isActive: true },
      { priority: 'Normal', label: 'Normal', description: null, displayOrder: 2, isActive: true },
      { priority: 'High', label: 'High', description: null, displayOrder: 3, isActive: true },
      { priority: 'Urgent', label: 'Urgent', description: null, displayOrder: 4, isActive: true },
    ] })
    if (path === '/api/public/organizations/campus/submission-options') return route.fulfill({
      json: { ...profile, allowRegisteredSubmissions: true, allowGuestSubmissions: false },
    })
    if (path === '/api/public/organizations/campus/categories') return route.fulfill({ json: { items: [{ id: 1, name: 'Campus access' }] } })
    if (path === '/api/public/organizations/campus/departments') return route.fulfill({ json: { items: [{ id: 2, name: 'Campus support' }] } })
    if (path === '/api/organizations/1/workspace') return route.fulfill({ json: {
      total: 1, open: 1, inProgress: 0, unassigned: 0, overdue: 0, urgent: 0, completed: 0, awaitingReply: 0,
      newAssignments: 1, asOf: now, recent: [],
      focus: [{ id: 42, subject: 'Assigned campus complaint', status: 'Submitted', priority: casePriority, submittedAt: now, assignedAt: now }],
    } })
    const complaintPath = '/api/organizations/1/complaints/42'
    if (path === complaintPath) return route.fulfill({ json: {
      id: 42, subject: 'Assigned campus complaint', description: 'Test complaint', status: 'Submitted',
      priority: casePriority, submittedAt: now, canChangePriority: true, allowedTransitions: [],
    } })
    if (path === complaintPath + '/priority') {
      expect(request.method()).toBe('PATCH')
      expect(request.postDataJSON()).toEqual({ priority: 'High' })
      casePriority = 'High'
      return route.fulfill({ json: { id: 42, priority: casePriority, updatedAt: now } })
    }
    if (path === complaintPath + '/messages' || path === complaintPath + '/attachments') return route.fulfill({ json: [] })
    return route.fulfill({ status: 404 })
  })

  async function signIn() {
    await page.goto('/login')
    await page.getByLabel('Email address').fill('operator@example.invalid')
    await page.getByLabel('Password', { exact: true }).fill('test-password')
    await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  }

  await signIn()
  await page.getByRole('button', { name: 'Campus Services', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Organization overview' })).toBeVisible()
  await page.getByRole('link', { name: 'Settings', exact: true }).click()
  await page.getByRole('link', { name: 'Organization profile', exact: true }).click()
  await page.getByLabel('Organization name').fill('Student Services')
  await page.getByLabel('Public description').fill('Campus complaints office')
  await page.getByLabel('Website', { exact: true }).fill('https://example.invalid/help')
  await page.getByLabel('Public contact email').fill('help@example.invalid')
  await page.getByRole('button', { name: 'Save profile' }).click()
  await expect(page.getByText('Organization profile saved.')).toBeVisible()
  await expect(page.locator('#active-organization')).toHaveValue('1')
  await expect(page.locator('#active-organization option:checked')).toContainText('Student Services')

  await page.getByRole('link', { name: 'Organization setup' }).click()
  await page.getByRole('link', { name: 'Manage priorities' }).click()
  const high = page.getByRole('group', { name: 'High level' })
  await high.getByLabel('Display name').fill('Time sensitive')
  await high.getByLabel('Description').fill('Address promptly')
  await high.getByLabel('Display position').selectOption('1')
  await page.getByRole('group', { name: 'Low level' }).getByLabel('Available for assignment').uncheck()
  await page.getByRole('button', { name: 'Save priorities' }).click()
  await expect(page.getByText('Priority options saved.')).toBeVisible()
  await expect(page.getByRole('group', { name: 'Normal level' }).getByRole('checkbox')).toBeDisabled()

  await page.locator('#active-organization').selectOption('2')
  await page.getByRole('link', { name: 'Settings', exact: true }).click()
  await page.getByRole('link', { name: 'Complaint priorities' }).click()
  await expect(page.getByRole('group', { name: 'Low level' }).getByLabel('Display name')).toHaveValue('Facilities routine')
  await expect(page.getByRole('group', { name: 'High level' }).getByLabel('Display name')).toHaveValue('High')

  await page.goto('/public/organizations/campus')
  await expect(page.getByText('Campus complaints office')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Organization website' })).toHaveAttribute('href', 'https://example.invalid/help')
  await expect(page.getByRole('link', { name: 'Contact the organization' })).toHaveAttribute('href', 'mailto:help@example.invalid')
  await expect(page.getByRole('option', { name: 'Campus access' })).toBeAttached()
  await expect(page.getByRole('option', { name: 'Campus support' })).toBeAttached()

  owner = false
  await signIn()
  await page.getByRole('button', { name: 'Student Services', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'My work dashboard' })).toBeVisible()
  await page.getByRole('link', { name: 'Assigned campus complaint', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Assigned campus complaint' })).toBeVisible()
  const priority = page.getByLabel('Priority', { exact: true })
  await expect(priority.getByRole('option', { name: 'Low' })).toHaveCount(0)
  await priority.selectOption({ label: 'Time sensitive' })
  await expect(page.getByText('Address promptly')).toBeVisible()
  await page.getByRole('button', { name: 'Update priority' }).click()
  await expect(page.getByText('Time sensitive', { exact: true })).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
})
