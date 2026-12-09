import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

const apiUrl = /^https?:\/\/[^/]+\/api\//
const person = { id: 31, fullName: 'Chanda Mwale', email: 'chanda@example.invalid', isPlatformAdmin: false, mustChangePassword: false }

async function signedIn(page: Page) {
  await page.route(apiUrl, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/auth/refresh')
      return route.fulfill({ json: { accessToken: 'access', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 1_800_000).toISOString(), user: person } })
    if (path === '/api/me')
      return route.fulfill({ json: { ...person, isActive: true, emailConfirmed: true, memberships: [], suspendedOrganizations: [] } })
    return route.fulfill({ status: 404 })
  })
  await page.addInitScript(() => localStorage.setItem('ccms.signedIn', '1'))
  await page.goto('/account')
}

test('the phone menu buttons are hidden on a wide screen and shown on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await signedIn(page)
  const open = page.locator('button[aria-label="Open navigation"]')
  const close = page.locator('button[aria-label="Close menu"]')
  await expect(page.getByRole('button', { name: /account menu/i })).toBeVisible()
  await expect(open).toBeHidden()
  await expect(close).toBeHidden()

  await page.setViewportSize({ width: 360, height: 780 })
  await expect(open).toBeVisible()
  await open.click()
  await expect(close).toBeVisible()
})

test('the account menu button is named after what it shows', async ({ page }) => {
  await signedIn(page)
  await expect(page.getByRole('button', { name: 'CM, account menu' })).toBeVisible()
  const scan = await new AxeBuilder({ page }).withRules(['label-content-name-mismatch']).analyze()
  expect(scan.violations).toEqual([])
})
