import { expect, test } from '@playwright/test'

const reference = 'CMP-00000000000000000000000000000008'
const now = '2026-11-23T10:00:00Z'

test('a guest can follow public updates and upload and download evidence on mobile', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  const root = `/api/public/complaints/${reference}`
  const evidence = { id: 5, originalFileName: 'evidence.txt', sizeBytes: 14, visibility: 'Public', contentType: 'text/plain' }
  let uploadStarted = () => {}
  let finishUpload = () => {}
  const uploading = new Promise<void>((resolve) => { uploadStarted = resolve })
  const uploadResponse = new Promise<void>((resolve) => { finishUpload = resolve })

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const url = new URL(request.url())
    if (!url.pathname.startsWith(root)) return route.fulfill({ status: 404 })
    expect(request.headers()['x-guest-access-token']).toBe('test-guest-credential')
    expect(request.headers().authorization).toBeUndefined()
    if (url.pathname === root + '/timeline') {
      const older = url.searchParams.get('before') === 'older-page'
      return route.fulfill({ json: {
        subject: 'Service interruption', status: 'Resolved', submittedAt: now, nextCursor: older ? null : 'older-page',
        items: older ? [{ kind: 'Submitted', status: 'Submitted', occurredAt: now }]
          : [
              { kind: 'StatusChanged', status: 'Resolved', occurredAt: '2026-11-23T12:00:00Z' },
              { kind: 'PublicReply', body: 'Your service was restored.', occurredAt: '2026-11-23T11:00:00Z' },
            ],
      } })
    }
    if (url.pathname === root + '/attachments' && request.method() === 'POST') {
      expect(request.headers()['content-type']).toMatch(/^multipart\/form-data;\s*boundary=/i)
      expect(request.postDataBuffer()?.toString()).toContain('filename="evidence.txt"')
      uploadStarted()
      await uploadResponse
      return route.fulfill({ status: 201, json: evidence })
    }
    if (url.pathname === root + '/attachments') return route.fulfill({ json: [] })
    if (url.pathname === root + '/attachments/5') return route.fulfill({ body: 'Sample evidence', contentType: 'text/plain' })
    return route.fulfill({ status: 404 })
  })

  await page.goto(`/public/complaints/${reference}/track`)
  await page.getByLabel('Tracking credential').fill('test-guest-credential')
  await page.getByRole('button', { name: 'View complaint' }).click()
  await expect(page.getByText('Your service was restored.')).toBeVisible()
  await page.getByRole('button', { name: 'Load older updates' }).click()
  await expect(page.getByRole('heading', { name: 'Complaint received' })).toBeVisible()
  await page.getByLabel('Choose a file').setInputFiles({ name: 'evidence.txt', mimeType: 'text/plain', buffer: Buffer.from('Sample evidence') })
  await page.getByRole('button', { name: 'Upload file' }).click()
  await uploading
  await expect(page.getByRole('progressbar', { name: 'Attachment upload progress' })).toBeVisible()
  finishUpload()
  await expect(page.getByText('evidence.txt was uploaded.')).toBeVisible()

  const downloadPromise = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Download evidence.txt' }).click()
  const download = await downloadPromise
  expect(download.suggestedFilename()).toBe('evidence.txt')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
})

test('staff see internal activity and service deadlines in complaint detail', async ({ page }) => {
  const root = '/api/organizations/17/complaints/42'
  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: {
      accessToken: 'staff-session', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 600_000).toISOString(),
      user: { id: 2, email: 'staff@example.invalid', fullName: 'Assigned handler' },
    } })
    if (path === '/api/me') return route.fulfill({ json: { memberships: [{ id: 17, name: 'Service Desk', slug: 'service-desk', role: 'ComplaintHandler' }] } })
    if (path === root) return route.fulfill({ json: {
      id: 42, organizationId: 17, subject: 'Service interruption', description: 'Service is out.',
      status: 'In progress', priority: 'Urgent', publicReference: reference, submittedAt: now,
      assignedToUserId: 2, assignedTo: 'Assigned handler', workflowState: 'Investigating',
      allowedTransitions: [], canWriteStaffMessages: true, canWriteOwnMessages: false, canAssign: false,
    } })
    if (path === root + '/messages') return route.fulfill({ json: [] })
    if (path === root + '/attachments') return route.fulfill({ json: [] })
    if (path === root + '/activity') return route.fulfill({ json: { nextCursor: null, items: [
      { eventType: 'InternalNote', source: 'Communication', sourceId: 1, occurredAt: now, visibility: 'Internal' },
      { eventType: 'AssignmentChanged', source: 'Assignment', sourceId: 1, occurredAt: now, current: 'Assigned handler' },
    ] } })
    if (path === root + '/sla') return route.fulfill({ json: { hasSla: true, cycles: [{
      id: 1, cycleNumber: 1, responseDueAt: now, resolutionDueAt: now, firstResponseAt: null, resolvedAt: null,
      responseOverdue: true, resolutionOverdue: false, isCurrent: true,
    }] } })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/complaints/42')
  await page.getByLabel('Email address').fill('staff@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('tab', { name: 'History' }).click()
  await expect(page.getByRole('heading', { name: 'Case activity' })).toBeVisible()
  await expect(page.getByText('Staff only', { exact: true })).toBeVisible()
  await expect(page.getByText('Unassigned → Assigned handler')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Service deadlines' })).toBeVisible()
  await expect(page.getByText('Overdue', { exact: true })).toBeVisible()
})
