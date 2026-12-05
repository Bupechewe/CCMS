import { expect, test } from '@playwright/test'

test('input icons do not cover the typed text', async ({ page }) => {
  await page.goto('/register')
  for (const label of ['Full name', 'Email address', 'Password', 'Confirm password']) {
    const padding = await page.getByLabel(label, { exact: true })
      .evaluate((input) => parseFloat(getComputedStyle(input).paddingLeft))
    expect(padding, label).toBeGreaterThanOrEqual(40)
  }
})

test('the phone menu takes focus, closes on Escape and returns focus; sign-in keeps the destination', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/auth/login') {
      await route.fulfill({ json: {
        accessToken: 'menu-test-session', tokenType: 'Bearer',
        expiresAt: new Date(Date.now() + 300_000).toISOString(),
        user: { id: 1, email: 'operator@example.invalid', fullName: 'Operator' },
      } })
    } else if (path === '/api/me') {
      await route.fulfill({ json: { memberships: [] } })
    } else {
      await route.fulfill({ status: 404 })
    }
  })

  await page.goto('/work-history')
  await expect(page).toHaveURL(/\/login$/)
  await page.getByLabel('Email address').fill('operator@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page).toHaveURL(/\/work-history$/)

  const open = page.getByRole('button', { name: 'Open navigation' })
  const close = page.getByRole('button', { name: 'Close menu' })
  await open.click()
  await expect(close).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(close).toBeHidden()
  await expect(open).toBeFocused()

  await open.click()
  await close.click()
  await expect(open).toBeFocused()
})
