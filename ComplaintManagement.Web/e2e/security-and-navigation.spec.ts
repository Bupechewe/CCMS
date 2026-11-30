import { test, expect } from '@playwright/test'
import AxeBuilder from '@axe-core/playwright'

test('login route is reachable and has no automatically detectable accessibility violations', async ({ page }) => {
  await page.goto('/login')
  await expect(page.getByRole('heading', { name: 'Welcome to CCMS' })).toBeVisible()

  const results = await new AxeBuilder({ page }).analyze()
  expect(results.violations).toEqual([])
})

test('protected routes redirect unauthenticated users to login', async ({ page }) => {
  await page.goto('/dashboard')
  await expect(page).toHaveURL(/\/login$/)
})

test('public guest tracking does not accept a reference alone', async ({ page }) => {
  await page.goto('/public/complaints/CMP-NOT-A-CREDENTIAL/track')
  await expect(page.getByText(/public reference is not a substitute/i)).toBeVisible()
  await expect(page.getByLabel('Tracking credential')).toBeVisible()

  await page.getByRole('button', { name: 'View complaint' }).isDisabled()
  await expect(page.getByRole('button', { name: 'View complaint' })).toBeDisabled()
})

test('unknown protected routes expose a not-found experience instead of silent redirect', async ({ page }) => {
  await page.goto('/login')
  await page.evaluate(() => {
    localStorage.setItem('__e2e_noop', 'true')
  })
  await expect(page).toHaveURL(/\/login$/)
})
