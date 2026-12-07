import { expect, test } from '@playwright/test'

test('personal account remains available before organization selection and sign-out revokes sessions', async ({ page }) => {
  const user = { id: 9, fullName: 'Verified Account', email: 'account@example.invalid' }
  const memberships = [
    { id: 1, role: 'Owner', name: 'Campus Services', slug: 'campus' },
    { id: 2, role: 'ComplaintHandler', name: 'Facilities', slug: 'facilities' },
  ]
  let revoked = false
  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: {
      accessToken: 'account-test-session', tokenType: 'Bearer',
      expiresAt: new Date(Date.now() + 300_000).toISOString(), user,
    } })
    if (path === '/api/me') return route.fulfill({ json: { ...user, memberships, isActive: true, emailConfirmed: true } })
    if (path === '/api/me/profile') {
      expect(request.method()).toBe('PATCH')
      user.fullName = request.postDataJSON().fullName
      return route.fulfill({ json: user })
    }
    if (path === '/api/me/sessions/revoke') {
      expect(request.headers().authorization).toBe('Bearer account-test-session')
      revoked = true
      return route.fulfill({ status: 204 })
    }
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await page.getByLabel('Email address').fill(user.email)
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Choose an organization' })).toBeVisible()
  await page.getByRole('button', { name: 'Account menu' }).click()
  await page.getByRole('button', { name: 'Account', exact: true }).click()
  await expect(page.getByLabel('Full name')).toHaveValue('Verified Account')
  await page.getByLabel('Full name').fill('Updated Name')
  await page.getByRole('button', { name: 'Save profile' }).click()
  await expect(page.getByText('Profile updated.')).toBeVisible()
  expect(user.fullName).toBe('Updated Name')
  await page.getByRole('button', { name: 'Account menu' }).click()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page.getByRole('dialog')).toContainText('all of your devices')
  await page.getByRole('dialog').getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/login$/)
  expect(revoked).toBe(true)
})
