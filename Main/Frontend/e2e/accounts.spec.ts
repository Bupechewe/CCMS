import { expect, test, type Page, type Route } from '@playwright/test'
import AxeBuilder from '@axe-core/playwright'

test.use({ timezoneId: 'Africa/Lusaka' })

const apiUrl = /^https?:\/\/[^/]+\/api\//

const session = (user: object) => ({
  accessToken: 'access', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 1_800_000).toISOString(), user,
})

async function signIn(page: Page, email: string) {
  await page.getByLabel('Email address').fill(email)
  await page.getByLabel('Password', { exact: true }).fill('Original1!')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
}

test('a reload keeps the person signed in, and a refused refresh signs them out', async ({ page }) => {
  const user = { id: 3, fullName: 'Mutale Banda', email: 'mutale@example.invalid', isPlatformAdmin: false, mustChangePassword: false }
  let refreshes = 0
  let ended = false
  await page.route(apiUrl, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: session(user) })
    if (path === '/api/auth/refresh') {
      expect(request.headers()['x-ccms-session']).toBe('1')
      refreshes += 1
      return ended ? route.fulfill({ status: 401, json: { code: 'session_ended' } }) : route.fulfill({ json: session(user) })
    }
    if (path === '/api/me') return route.fulfill({ json: { ...user, isActive: true, emailConfirmed: true, memberships: [], suspendedOrganizations: [] } })
    return route.fulfill({ status: 404 })
  })
  // Records whether the sign-in page was ever drawn, even for a moment.
  await page.addInitScript(() => {
    new MutationObserver(() => {
      if (document.body?.textContent?.includes('Welcome to CCMS')) document.documentElement.dataset.sawSignIn = 'yes'
    }).observe(document, { subtree: true, childList: true })
  })

  await page.goto('/login')
  await signIn(page, user.email)
  await page.getByRole('button', { name: 'Account menu' }).click()
  await page.getByRole('button', { name: 'Account', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Account', level: 1 })).toBeVisible()

  await page.reload()
  await expect(page.getByRole('heading', { name: 'Account', level: 1 })).toBeVisible()
  await expect(page).toHaveURL(/\/account$/)
  expect(refreshes).toBe(1)
  await expect(page.locator('html')).not.toHaveAttribute('data-saw-sign-in', 'yes')
  expect(await page.evaluate(() => JSON.stringify([{ ...localStorage }, { ...sessionStorage }]))).not.toContain('"access"')

  ended = true
  await page.reload()
  await expect(page).toHaveURL(/\/login$/)
  await expect(page.getByText('Your session ended, so you were signed out.')).toBeVisible()
})

test('a platform administrator suspends an account with a reason and never asks for complaint data', async ({ page }) => {
  const admin = { id: 1, fullName: 'Platform Admin', email: 'admin@example.invalid', isPlatformAdmin: true, mustChangePassword: false }
  let status = 'Active'
  let sent: unknown
  const requested: string[] = []
  const account = () => ({
    id: 8, fullName: 'Thandiwe Phiri', email: 'thandiwe@example.invalid', status, emailConfirmed: true,
    isPlatformAccount: false, isPlatformAdmin: false, lockedUntil: null, createdAt: '2026-11-30T22:30:00Z',
    suspendedAt: status === 'Suspended' ? '2026-12-08T08:00:00Z' : null,
  })
  await page.route(apiUrl, async (route: Route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    requested.push(path)
    if (path === '/api/auth/login') return route.fulfill({ json: session(admin) })
    if (path === '/api/admin/overview') return route.fulfill({ json: { totalAccounts: 1, activeAccounts: 1, suspendedAccounts: 0, totalOrganizations: 0, suspendedOrganizations: 0, platformAdministrators: 1 } })
    if (path === '/api/admin/health') return route.fulfill({ json: { checks: [{ name: 'database', status: 'Healthy' }], email: { deliveryEnabled: true, pending: 0, failed: 0, oldestPendingAt: null }, jobs: [] } })
    if (path === '/api/admin/audit') return route.fulfill({ json: { items: [], page: 1, pageSize: 10, total: 0 } })
    if (path === '/api/admin/accounts') return route.fulfill({ json: { items: [account()], page: 1, pageSize: 20, total: 1 } })
    if (path === '/api/admin/accounts/8') return route.fulfill({ json: { account: account(), organizations: [{ id: 2, name: 'Campus Services', role: 'ComplaintHandler' }] } })
    if (path === '/api/admin/accounts/8/suspend') {
      sent = request.postDataJSON()
      status = 'Suspended'
      return route.fulfill({ status: 204 })
    }
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await signIn(page, admin.email)
  await expect(page).toHaveURL(/\/admin\/overview$/)
  await page.getByRole('navigation', { name: 'Administration sections' }).getByRole('link', { name: 'Accounts' }).click()
  await expect(page).toHaveURL(/\/admin\/accounts$/)
  await page.getByRole('link', { name: 'Thandiwe Phiri' }).click()
  // Half past ten at night in UTC is already the next day in Lusaka.
  await expect(page.getByText(/Dec 1, 2026/)).toBeVisible()

  await page.getByRole('button', { name: 'Suspend account' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: 'Suspend account' })).toBeDisabled()
  await dialog.getByLabel('Reason (kept in the audit trail)').fill('Reported as compromised')
  await dialog.getByRole('button', { name: 'Suspend account' }).click()

  await expect(page.getByText('Account suspended.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Restore account' })).toBeVisible()
  expect(sent).toEqual({ reason: 'Reported as compromised' })
  expect(requested.filter((path) => !/^\/api\/(auth|admin|me)(\/|$)/.test(path))).toEqual([])
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])

  // The admin screens work on a phone without sideways scrolling.
  await page.setViewportSize({ width: 360, height: 740 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
})

test('an account is recovered with a backup code and a new email address', async ({ page }) => {
  const bodies: Record<string, unknown> = {}
  await page.route(apiUrl, async (route) => {
    const path = new URL(route.request().url()).pathname
    bodies[path] = route.request().postDataJSON()
    if (path === '/api/auth/recover/start') return route.fulfill({ json: { message: 'If the details are correct, a code was sent to the new address.' } })
    if (path === '/api/auth/recover/complete') return route.fulfill({ json: { message: 'Your account is recovered.' } })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await page.getByRole('link', { name: 'Recover with a backup code' }).click()
  await expect(page.getByRole('heading', { name: 'Recover your account' })).toBeVisible()
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])
  await page.getByLabel('Email address on the account').fill('lost@example.invalid')
  await page.getByLabel('Backup code').fill('abcde-fghjk')
  await page.getByLabel('New email address').fill('found@example.invalid')
  await page.getByRole('button', { name: 'Send code to new email' }).click()
  await page.getByLabel('6-digit code').fill('482913')
  await page.getByLabel('New password', { exact: true }).fill('Fresh-pass1')
  await page.getByLabel('Confirm new password').fill('Fresh-pass1')
  await page.getByRole('button', { name: 'Recover account' }).click()

  await expect(page.getByText('Account recovered')).toBeVisible()
  expect(bodies['/api/auth/recover/complete']).toEqual({
    email: 'lost@example.invalid', backupCode: 'abcde-fghjk', newEmail: 'found@example.invalid',
    emailCode: '482913', newPassword: 'Fresh-pass1', confirmPassword: 'Fresh-pass1',
  })
  await page.getByRole('link', { name: 'Continue to sign in' }).click()
  await expect(page).toHaveURL(/\/login$/)
})

test('a starting password must be changed before anything else opens', async ({ page }) => {
  const user = { id: 1, fullName: 'First Admin', email: 'first@example.invalid', isPlatformAdmin: true, mustChangePassword: true }
  const requested: string[] = []
  await page.route(apiUrl, async (route) => {
    const path = new URL(route.request().url()).pathname
    requested.push(path)
    if (path === '/api/auth/login') return route.fulfill({ json: session(user) })
    if (path === '/api/me/password') return route.fulfill({ status: 204 })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await signIn(page, user.email)
  await expect(page.getByRole('heading', { name: 'Change your password' })).toBeVisible()
  expect(requested).toEqual(['/api/auth/login'])
  await page.getByLabel('Current password').fill('Original1!')
  await page.getByLabel('New password', { exact: true }).fill('Chosen-pass2')
  await page.getByRole('button', { name: 'Change password' }).click()
  await expect(page).toHaveURL(/\/login$/)
  await expect(page.getByText('Password changed. Sign in with your new password.')).toBeVisible()
})
