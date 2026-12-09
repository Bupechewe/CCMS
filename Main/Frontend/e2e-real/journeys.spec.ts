// The main journeys through the real API and database. Each step builds on the one before it.
import { expect, test, type Page } from '@playwright/test'
import { apiToken, mailTo, password, register, signIn, stack, url } from './helpers'

test.describe.configure({ mode: 'serial' })

const run = Date.now().toString(36)
const owner = `owner-${run}@example.invalid`
const handler = `handler-${run}@example.invalid`
const complainant = `complainant-${run}@example.invalid`
const slug = `harbour-services-${run}`
const organizationName = `Harbour Services ${run}`
const registeredSubject = 'Street light is broken'

let organizationId: number

async function signOut(page: Page) {
  await page.context().clearCookies()
  await page.evaluate(() => { localStorage.clear(); sessionStorage.clear() })
}

test('the first platform administrator signs in and must change the starting password', async ({ page }) => {
  const { adminEmail, adminPassword } = stack()
  await signIn(page, adminEmail, adminPassword)
  await expect(page.getByRole('heading', { name: 'Change your password' })).toBeVisible()
  // Nothing else opens first.
  await page.goto(url('/admin/accounts'))
  await expect(page.getByRole('heading', { name: 'Change your password' })).toBeVisible()

  await page.getByLabel('Current password').fill(adminPassword)
  await page.getByLabel('New password').fill(password)
  await page.getByRole('button', { name: 'Change password' }).click()
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeVisible()

  await page.getByLabel('Email address').fill(adminEmail)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  const accept = page.getByRole('button', { name: 'Accept and continue' })
  const area = page.getByText('CCMS platform administration')
  await expect(accept.or(area)).toBeVisible()
  if (await accept.isVisible()) {
    await page.getByRole('checkbox').check()
    await accept.click()
  }
  await expect(area).toBeVisible()
})

test('an owner registers, verifies, creates an organization and completes setup', async ({ page }) => {
  await register(page, 'Olivia Owner', owner)
  await signIn(page, owner)
  await page.getByRole('link', { name: 'Create an organization' }).first().click()
  await page.getByLabel('Organization name').fill(organizationName)
  await expect(page.getByLabel('Public portal address')).toHaveValue(slug)
  await page.getByRole('button', { name: 'Create organization' }).click()
  await expect(page.getByRole('heading', { name: 'Organization setup' })).toBeVisible()
  organizationId = Number(new URL(page.url()).searchParams.get('organization'))
  expect(organizationId).toBeGreaterThan(0)

  await page.getByRole('link', { name: 'Set up workflow' }).click()
  await page.getByRole('button', { name: 'Use standard workflow' }).click()
  await page.getByRole('button', { name: 'Publish workflow' }).click()
  await expect(page.getByText(/was published/)).toBeVisible()

  await page.goto(url('/settings'))
  await page.getByRole('checkbox', { name: /Guest submissions/ }).check()
  const saved = page.waitForResponse((r) => r.request().method() !== 'GET' && r.url().includes('/complaint-submission-settings'))
  await page.getByRole('button', { name: 'Save submission settings' }).click()
  expect((await saved).ok()).toBeTruthy()

  await page.goto(url('/settings/setup'))
  await expect(page.getByRole('definition').filter({ hasText: 'Enabled' }).nth(1)).toBeVisible()
  await page.getByRole('button', { name: 'Complete initial setup' }).click()
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url('/settings/setup'))
  await expect(page.getByText('Initial setup is complete.')).toBeVisible()
})

test('a public complaint retried with the same key is created once, and can be tracked', async ({ page, request }) => {
  await page.goto(url(`/public/organizations/${slug}`))
  await page.getByRole('button', { name: 'Guest' }).click()
  await page.getByLabel('Your name').fill('Grace Guest')
  await page.getByLabel('Email address').fill(`guest-${run}@example.invalid`)
  await page.getByLabel('Subject').fill('Water leak on the main road')
  await page.getByLabel('Description').fill('Water has been running since Monday.')
  await page.getByRole('checkbox').check()

  const sent = page.waitForRequest((r) => r.method() === 'POST' && r.url().includes('/complaints'))
  await page.getByRole('button', { name: 'Submit complaint' }).click()
  const submission = await sent
  await expect(page.getByRole('heading', { name: 'Complaint submitted' })).toBeVisible()
  const first = await (await submission.response())!.json() as { reference: string, guestAccessToken: string }

  // The same request again, as a double click or a retry after a lost answer would send it.
  const headers = await submission.allHeaders()
  expect(headers['idempotency-key']).toBeTruthy()
  const again = await request.post(submission.url(), {
    headers: { 'Idempotency-Key': headers['idempotency-key'], 'Content-Type': 'application/json' },
    data: submission.postData()!,
  })
  expect(again.ok()).toBeTruthy()
  expect(again.headers()['idempotency-replayed']).toBe('true')
  expect((await again.json() as { reference: string }).reference).toBe(first.reference)

  const token = await apiToken(request, owner)
  const queue = await request.get(url(`/api/organizations/${organizationId}/work-queue`),
    { headers: { Authorization: `Bearer ${token}` } })
  expect(queue.ok()).toBeTruthy()
  expect((await queue.json() as { items: unknown[] }).items).toHaveLength(1)

  await page.goto(url('/track'))
  await page.getByLabel('Complaint reference').fill(first.reference)
  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByLabel('Tracking credential').fill(first.guestAccessToken)
  await page.getByRole('button', { name: 'View complaint' }).click()
  await expect(page.getByText('Water leak on the main road')).toBeVisible()
})

test('a handler replies publicly, and the registered complainant sees the reply and the unread count', async ({ page }) => {
  await register(page, 'Hanna Handler', handler)
  await register(page, 'Chanda Complainant', complainant)

  await signIn(page, owner)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url('/settings'))
  await page.locator('#invite-email').fill(handler)
  await page.locator('#invite-role').selectOption('ComplaintHandler')
  await page.getByRole('button', { name: 'Send invitation' }).click()
  const invitation = await mailTo(handler, /href="([^"]*\/accept-invitation[^"]*)"/)
  await signOut(page)

  await page.goto(invitation)
  await page.getByRole('button', { name: 'Sign in to accept' }).click()
  await page.getByLabel('Email address').fill(handler)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('button', { name: 'Accept invitation' }).click()
  await expect(page.getByText(/Invitation accepted/)).toBeVisible()
  await signOut(page)

  await signIn(page, complainant)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url(`/public/organizations/${slug}`))
  await page.getByRole('button', { name: 'Registered account' }).click()
  await page.getByLabel('Subject').fill(registeredSubject)
  await page.getByLabel('Description').fill('The light outside number 12 has been off for a week.')
  await page.getByRole('checkbox').check()
  await page.getByRole('button', { name: 'Submit complaint' }).click()
  await expect(page.getByRole('heading', { name: 'Complaint submitted' })).toBeVisible()
  await signOut(page)

  await signIn(page, owner)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url('/complaints'))
  await page.getByRole('link', { name: registeredSubject }).first().click()
  await page.getByLabel('Complaint handler').selectOption({ label: 'Hanna Handler' })
  await page.getByRole('button', { name: 'Update assignment' }).click()
  await expect(page.getByText('Assignment updated.')).toBeVisible()
  await signOut(page)

  await signIn(page, handler)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url('/complaints'))
  await page.getByRole('link', { name: registeredSubject }).first().click()
  await page.getByLabel('Message type').selectOption('PublicReply')
  await page.getByLabel('Message', { exact: true }).fill('A technician will visit on Thursday.')
  await page.getByRole('button', { name: 'Send message' }).click()
  await expect(page.getByText('Message sent.')).toBeVisible()
  await signOut(page)

  await signIn(page, complainant)
  await expect(page.getByRole('link', { name: /Notifications, [1-9]\d* unread/ })).toBeVisible()
  await page.getByRole('link', { name: /Notifications, \d+ unread/ }).click()
  await page.getByRole('button', { name: /^Open: New reply from the organization/ }).click()
  await expect(page.getByText('A technician will visit on Thursday.')).toBeVisible()
  // The reply was also emailed, without its text.
  await mailTo(complainant, /New reply from the organization/)
})

test('a reload keeps the session through the refresh token', async ({ page }) => {
  await signIn(page, owner)
  await expect(page).toHaveURL(/\/dashboard/)
  const cookie = (await page.context().cookies()).find((c) => c.name === 'ccms_refresh')
  expect(cookie).toMatchObject({ httpOnly: true, secure: true, sameSite: 'Strict', path: '/api/auth/refresh' })

  const refreshed = page.waitForResponse((r) => r.url().endsWith('/api/auth/refresh'))
  await page.reload()
  expect((await refreshed).status()).toBe(200)
  // The API does not name its server software, and nothing may keep a copy of what it answers.
  expect((await refreshed).headers()).toMatchObject({ 'cache-control': 'private, no-store' })
  expect((await refreshed).headers().server).toBeUndefined()
  await expect(page.getByRole('button', { name: /account menu/i })).toBeVisible()
  await expect(page).toHaveURL(/\/dashboard/)
  const stored = await page.evaluate(() => JSON.stringify({ ...localStorage, ...sessionStorage }))
  expect(stored).not.toContain('eyJ')
})

test('an export downloads and is recorded in the audit log', async ({ page, request }) => {
  await signIn(page, owner)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url('/reports'))
  const downloading = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Export CSV' }).click()
  const download = await downloading
  expect(download.suggestedFilename()).toMatch(/^complaint-report-.*\.csv$/)
  const chunks: Buffer[] = []
  for await (const chunk of await download.createReadStream()) chunks.push(chunk as Buffer)
  expect(Buffer.concat(chunks).subarray(0, 3)).toEqual(Buffer.from([0xef, 0xbb, 0xbf]))

  const token = await apiToken(request, owner)
  const audit = await request.get(url(`/api/organizations/${organizationId}/audit-events?pageSize=100`),
    { headers: { Authorization: `Bearer ${token}` } })
  expect(audit.ok()).toBeTruthy()
  expect(await audit.text()).toMatch(/Export/)
})

test('an account deletion can be requested and then cancelled', async ({ page }) => {
  await signIn(page, complainant)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url('/account'))
  await page.getByLabel('Password to confirm deletion').fill(password)
  await page.getByRole('button', { name: 'Delete my account' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Delete my account' }).click()
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeVisible()
  await mailTo(complainant, /delet/i)

  await signIn(page, complainant)
  await page.getByRole('button', { name: 'Cancel deletion and sign in' }).click()
  await expect(page.getByRole('button', { name: /account menu/i })).toBeVisible()
  // The account works again, with nothing left pending.
  await page.goto(url('/account'))
  await expect(page.getByRole('button', { name: 'Delete my account' })).toBeVisible()
})
