import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

test.use({ timezoneId: 'Africa/Lusaka' })

const apiUrl = /^https?:\/\/[^/]+\/api\//
const admin = { id: 1, fullName: 'Platform Admin', email: 'admin@example.invalid', isPlatformAdmin: true, mustChangePassword: false }
const session = () => ({ accessToken: 'access', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 1_800_000).toISOString(), user: admin })

async function stubAdminApi(page: Page) {
  await page.route(apiUrl, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/auth/login' || path === '/api/auth/refresh') return route.fulfill({ json: session() })
    if (path === '/api/me') return route.fulfill({ json: { ...admin, isActive: true, emailConfirmed: true, memberships: [], suspendedOrganizations: [] } })
    if (path === '/api/admin/overview') return route.fulfill({ json: { totalAccounts: 12, activeAccounts: 9, suspendedAccounts: 2, totalOrganizations: 4, suspendedOrganizations: 1, platformAdministrators: 2 } })
    if (path === '/api/admin/health') return route.fulfill({ json: { checks: [{ name: 'database', status: 'Healthy' }], email: { deliveryEnabled: true, pending: 0, failed: 0, oldestPendingAt: null }, jobs: [] } })
    if (path === '/api/admin/audit') return route.fulfill({ json: { items: [{
      id: 1, eventType: 'AccountSuspended', occurredAt: '2026-12-08T08:00:00Z', actor: { id: 1, fullName: 'Platform Admin', email: null },
      account: { id: 8, fullName: 'Thandiwe Phiri', email: null }, organizationId: null, organizationName: null, reason: 'Reported as compromised', details: null, ipAddress: null,
    }], page: 1, pageSize: 10, total: 1 } })
    if (path === '/api/admin/accounts') return route.fulfill({ json: { items: [], page: 1, pageSize: 20, total: 0 } })
    if (path === '/api/admin/organizations') return route.fulfill({ json: { items: [], page: 1, pageSize: 20, total: 0 } })
    if (path.startsWith('/api/me/checklist')) return route.fulfill({ json: [] })
    return route.fulfill({ status: 404 })
  })
}

async function signIn(page: Page) {
  await page.goto('/login')
  await page.getByLabel('Email address').fill(admin.email)
  await page.getByLabel('Password', { exact: true }).fill('Original1!')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
}

async function settled(page: Page) {
  await page.waitForLoadState('networkidle')
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))))
}

const scrollsSideways = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)

test('the default administration route opens the overview', async ({ page }) => {
  await stubAdminApi(page)
  await signIn(page)
  await page.goto('/admin')
  await expect(page).toHaveURL(/\/admin\/overview$/)
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Figures' })).toContainText('Total accounts')
  await expect(page.getByText('Account suspended')).toBeVisible()
  await expect(page.getByText('Reason: Reported as compromised')).toBeVisible()
})

test('on a desktop the side panel stays in view and navigates, with no phone buttons showing', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await stubAdminApi(page)
  await signIn(page)
  const nav = page.getByRole('navigation', { name: 'Administration sections' })
  for (const name of ['Overview', 'Accounts', 'Organizations', 'Administrators', 'Audit', 'Health', 'My account'])
    await expect(nav.getByRole('link', { name })).toBeVisible()
  await expect(page.getByText('CCMS platform administration').first()).toBeVisible()
  await expect(page.getByRole('button', { name: 'Open navigation' })).toBeHidden()
  await expect(page.getByRole('button', { name: 'Close menu' })).toBeHidden()
  await expect(page.getByRole('button', { name: 'Close navigation' })).toBeHidden()

  const active = nav.getByRole('link', { name: 'Overview' })
  await expect(active).toHaveAttribute('aria-current', 'page')
  expect(await active.evaluate((el) => getComputedStyle(el).fontWeight)).toBe('700')
  expect(await active.evaluate((el) => getComputedStyle(el).borderLeftWidth)).toBe('0px')

  await nav.getByRole('link', { name: 'Organizations' }).click()
  await expect(page).toHaveURL(/\/admin\/organizations$/)
  await expect(nav.getByRole('link', { name: 'Organizations' })).toHaveAttribute('aria-current', 'page')
  await nav.getByRole('link', { name: 'Health' }).click()
  await expect(page.getByRole('heading', { name: 'System health' })).toBeVisible()
  await nav.getByRole('link', { name: 'Overview' }).click()
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
  await settled(page)
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])
  expect(await scrollsSideways(page)).toBe(false)
})

test('at 360 px the panel is a drawer: keyboard reachable only when open, closes three ways, returns focus', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await stubAdminApi(page)
  await signIn(page)
  const panel = page.locator('#admin-navigation')
  const open = page.getByRole('button', { name: 'Open navigation' })
  const close = page.getByRole('button', { name: 'Close menu' })

  // Closed: not visible, and the keyboard never lands inside it.
  await expect(panel).toBeHidden()
  expect(await panel.evaluate((el) => getComputedStyle(el).visibility)).toBe('hidden')
  await open.focus()
  for (let i = 0; i < 12; i++) {
    await page.keyboard.press('Tab')
    expect(await page.evaluate(() => document.activeElement?.closest('#admin-navigation') !== null)).toBe(false)
  }

  // Open: focus moves in, the page behind cannot be reached, and Tab stays in the drawer.
  await open.click()
  await expect(panel).toBeVisible()
  await expect(close).toBeFocused()
  await settled(page)
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])
  for (let i = 0; i < 14; i++) {
    await page.keyboard.press('Tab')
    expect(await page.evaluate(() => document.activeElement?.closest('#admin-navigation') !== null)).toBe(true)
  }

  await page.keyboard.press('Escape')
  await expect(panel).toBeHidden()
  await expect(open).toBeFocused()

  await open.click()
  await page.getByRole('button', { name: 'Close navigation' }).click({ position: { x: 340, y: 400 } })
  await expect(panel).toBeHidden()
  await expect(open).toBeFocused()

  await open.click()
  await panel.getByRole('link', { name: 'Accounts' }).click()
  await expect(page).toHaveURL(/\/admin\/accounts$/)
  await expect(panel).toBeHidden()
  await expect(open).toBeFocused()
  expect(await scrollsSideways(page)).toBe(false)
})

test('the overview has no sideways scroll or accessibility problems at 360 px', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await stubAdminApi(page)
  await signIn(page)
  await settled(page)
  expect(await scrollsSideways(page)).toBe(false)
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])
})

for (const size of [{ name: 'desktop', width: 1280, height: 800 }, { name: '360 px', width: 360, height: 740 }]) {
  test(`the landing page is complete and does not scroll sideways on ${size.name}`, async ({ page }) => {
    await page.setViewportSize(size)
    await page.goto('/')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    for (const name of ['How it works', 'Who it’s for', 'What you can do', 'Privacy and trust', 'Ready to get started?'])
      await expect(page.getByRole('region', { name })).toBeAttached()
    await expect(page.getByRole('link', { name: 'Privacy', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Terms', exact: true })).toBeVisible()
    await expect(page.getByRole('img', { name: /Illustration/ })).toBeVisible()
    await settled(page)
    expect(await scrollsSideways(page)).toBe(false)
    expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])
    await expect(page).toHaveTitle('Complaint management | CCMS')
    expect(await page.locator('meta[name="description"]').getAttribute('content')).toContain('complaints')
  })
}

test('the landing page entrance motion is off when reduced motion is requested', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  const names = await page.locator('.landing-rise').evaluateAll((els) => els.map((el) => getComputedStyle(el).animationName))
  expect(names.length).toBeGreaterThan(3)
  expect(names.every((name) => name === 'none')).toBe(true)
})
