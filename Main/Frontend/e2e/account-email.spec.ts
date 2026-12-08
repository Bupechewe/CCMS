import { expect, test } from '@playwright/test'

test('users can request a new verification link and a password reset from sign-in', async ({ page }) => {
  const address = 'account@example.invalid'
  await page.route('**/api/auth/resend-verification', async (route) => {
    expect(route.request().postDataJSON()).toEqual({ email: address })
    await route.fulfill({ json: { message: 'If an unverified account exists for this email address, a verification link will be sent.' } })
  })
  await page.route('**/api/auth/forgot-password', async (route) => {
    expect(route.request().postDataJSON()).toEqual({ email: address })
    await route.fulfill({ json: { message: 'If an eligible account exists for this email address, a reset code will be sent.' } })
  })
  await page.goto('/login')
  await page.getByRole('link', { name: 'Resend verification email' }).click()
  // The sign-in page has the same field label, so wait for the new page before typing.
  await expect(page.getByRole('heading', { name: 'Request a verification link' })).toBeVisible()
  await page.getByLabel('Email address').fill(address)
  await page.getByRole('button', { name: 'Send verification link' }).click()
  await expect(page.getByRole('status')).toContainText('If an unverified account exists')
  await page.getByRole('link', { name: 'Return to sign in' }).click()

  await page.getByRole('link', { name: 'Forgot password?' }).click()
  await expect(page.getByRole('heading', { name: 'Forgot your password?' })).toBeVisible()
  await page.getByLabel('Email address').fill(address)
  await page.getByRole('button', { name: 'Send reset code' }).click()
  await expect(page).toHaveURL(/\/reset-password$/)
  await expect(page.getByText(/If an eligible account exists/)).toBeVisible()
  await expect(page.getByLabel('Email address')).toHaveValue(address)
  await expect(page.getByLabel('6-digit code')).toBeVisible()
})
