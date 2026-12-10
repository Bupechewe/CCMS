import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

test.use({ timezoneId: 'Africa/Lusaka' })

const user = { id: 24, email: 'new-user@example.invalid', fullName: 'New User' }
const login = () => ({ user, accessToken: 'entry-session', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 600_000).toISOString() })
const workspace = { total: 0, open: 0, resolved: 0, closed: 0, focus: [], recent: [], asOf: '2026-11-24T10:00:00Z' }
const api = /^https?:\/\/[^/]+\/api\//
const terms = { kind: 'terms', versionKey: 'platform:1', version: 1, body: 'Terms.', isDraft: true, confirmedOn: null, suspensionNotice: '' }

async function signIn(page: Page) {
  await page.getByLabel('Email address').fill(user.email)
  await page.getByLabel('Password', { exact: true }).fill('SecurePass!2026')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
}

async function register(page: Page) {
  await page.getByLabel('Full name').fill(user.fullName)
  await page.getByLabel('Email address').fill(user.email)
  await page.getByLabel('Password', { exact: true }).fill('SecurePass!2026')
  await page.getByLabel('Confirm password').fill('SecurePass!2026')
  await page.getByRole('checkbox', { name: /I agree to the terms/ }).check()
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('heading', { name: 'Verify your email' })).toBeVisible()
}

test('public home exposes the five entry points on mobile and opens only a CCMS portal address', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.route(api, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/submission-options')) return route.fulfill({ json: {
      name: 'Local Support', allowRegisteredSubmissions: true, allowGuestSubmissions: false, allowAnonymousSubmissions: true,
      anonymousRetentionDays: 90,
    } })
    return route.fulfill({ json: { items: [] } })
  })
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Every complaint heard, tracked and resolved.')
  // The hero and its entry card both offer the main actions.
  for (const name of ['Sign in', 'Create an organization', 'Accept an invitation', 'Submit a complaint', 'Track a complaint'])
    await expect(page.getByRole('link', { name, exact: true }).first()).toBeVisible()
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))))
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([])
  await page.getByRole('link', { name: 'Submit a complaint', exact: true }).first().click()
  await page.getByLabel('Organization portal').fill('https://outside.invalid/public/organizations/local-support')
  await page.getByRole('button', { name: 'Open complaint portal' }).click()
  await expect(page.getByRole('alert')).toContainText('on this site')
  await page.getByLabel('Organization portal').fill('local-support')
  await page.getByRole('button', { name: 'Open complaint portal' }).click()
  await expect(page).toHaveURL(/\/public\/organizations\/local-support$/)
  await expect(page.getByRole('button', { name: 'Anonymous', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Guest', exact: true })).toHaveCount(0)
})

test('an organization creator resumes after verification and can finish setup after a refresh', async ({ page }) => {
  let created = false
  let setupCompletedAt: string | null = null
  const organization = () => ({ id: 71, name: 'New Workspace', slug: 'new-workspace', role: 'Owner', setupCompletedAt })
  await page.route(api, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/public/legal/terms') return route.fulfill({ json: terms })
    if (path === '/api/auth/register') {
      expect(request.postDataJSON()).toMatchObject({ email: user.email, continueTo: '/organizations/new', acceptedTerms: 'platform:1' })
      expect(created).toBe(false)
      return route.fulfill({ status: 201, json: { email: user.email, message: 'Check your email.', emailConfirmed: false } })
    }
    if (path === '/api/auth/confirm-email') return route.fulfill({ json: { message: 'Email verified.' } })
    if (path === '/api/auth/login') return route.fulfill({ json: login() })
    if (path === '/api/me') return route.fulfill({ json: { ...user, memberships: created ? [organization()] : [] } })
    if (path === '/api/organizations' && request.method() === 'POST') {
      expect(request.postDataJSON()).toMatchObject({ name: 'New Workspace', publicContactEmail: 'contact@example.invalid' })
      created = true
      return route.fulfill({ status: 201, json: organization() })
    }
    if (path.endsWith('/setup/complete')) {
      setupCompletedAt = '2026-11-24T10:00:00Z'
      return route.fulfill({ json: { setupCompletedAt } })
    }
    if (path.endsWith('/complaint-submission-settings'))
      return route.fulfill({ json: { allowAnonymousSubmissions: true } })
    if (path.endsWith('/workspace')) return route.fulfill({ json: workspace })
    if (path.endsWith('/reports/summary')) return route.fulfill({ json: {
      from: '2026-11-01', to: '2026-11-24', dailySubmissionTrend: [],
      totalComplaints: 0, slaPerformance: { resolution: { compliancePercent: null } },
      resolutionPerformance: { averageHoursToFirstResolution: null },
      byStatus: [], byPriority: [], byDepartment: [], byCategory: [],
    } })
    return route.fulfill({ json: [] })
  })

  await page.goto('/')
  await page.getByRole('link', { name: 'Create an organization' }).first().click()
  await page.getByRole('link', { name: 'Create an account' }).click()
  await register(page)
  await page.goto('/verify-email?userId=24&token=verification&continue=%2Forganizations%2Fnew')
  await page.getByRole('link', { name: 'Continue to sign in' }).click()
  await signIn(page)
  await page.getByLabel('Organization name').fill('New Workspace')
  await page.getByLabel('Public contact email (optional)').fill('contact@example.invalid')
  await page.getByRole('button', { name: 'Create organization' }).click()
  await expect(page.getByRole('heading', { name: 'Organization setup' })).toBeVisible()
  await expect(page.getByText('Anonymous submissions')).toBeVisible()
  await page.goto('/settings/setup?organization=999')
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible()
  expect(setupCompletedAt).toBeNull()
  await page.goto('/settings/setup?organization=71')
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Organization setup' })).toBeVisible()
  await page.reload()
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Organization setup' })).toBeVisible()
  expect(setupCompletedAt).toBeNull()
  await page.getByRole('button', { name: 'Complete initial setup' }).click()
  await expect(page.getByRole('heading', { name: 'Organization overview' })).toBeVisible()
  expect(setupCompletedAt).toBeTruthy()
})

test('an invitation carries a new account through email verification and opens the assigned workspace', async ({ page, context }) => {
  const token = 'new-invitee-token'
  let accepted = false
  await context.route(api, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/public/invitations/preview') {
      expect(request.postDataJSON()).toEqual({ token })
      return route.fulfill({ json: {
        organization: 'Facilities', role: 'ComplaintHandler', expiresAt: new Date(Date.now() + 600_000).toISOString().slice(0, -1),
        matchesAccount: request.headers().authorization ? true : null,
      } })
    }
    if (path === '/api/public/legal/terms') return route.fulfill({ json: terms })
    if (path === '/api/auth/register') {
      expect(request.postDataJSON()).toMatchObject({ invitationToken: token, email: user.email })
      return route.fulfill({ status: 201, json: { email: user.email, message: 'Check your email.', emailConfirmed: false } })
    }
    if (path === '/api/auth/confirm-email') return route.fulfill({ json: { message: 'Email verified.' } })
    if (path === '/api/auth/login') return route.fulfill({ json: login() })
    if (path === '/api/organizations/invitations/accept') {
      expect(request.postDataJSON()).toEqual({ token })
      accepted = true
      return route.fulfill({ json: { message: 'Invitation accepted.', role: 'ComplaintHandler', organizationId: 31 } })
    }
    if (path === '/api/me') return route.fulfill({ json: { ...user, memberships: [
      { id: 12, role: 'Owner', name: 'Other workspace', slug: 'other' },
      ...(accepted ? [{ id: 31, role: 'ComplaintHandler', name: 'Facilities', slug: 'facilities' }] : []),
    ] } })
    if (path === '/api/organizations/31/workspace') return route.fulfill({ json: workspace })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/accept-invitation#token=' + token)
  await expect(page.getByText('Complaint handler', { exact: true })).toBeVisible()
  await expect(page).toHaveURL(/\/accept-invitation$/)
  await page.getByRole('link', { name: 'Create an account' }).click()
  await register(page)
  expect(accepted).toBe(false)

  const verification = await context.newPage()
  await verification.goto('/verify-email?userId=24&token=verification#invitation=' + token)
  await verification.getByRole('link', { name: 'Continue to sign in' }).click()
  await signIn(verification)
  await expect(verification.getByText('Facilities', { exact: true })).toBeVisible()
  expect(accepted).toBe(false)
  await verification.getByRole('button', { name: 'Accept invitation', exact: true }).click()
  await verification.getByRole('link', { name: 'Open organization workspace' }).click()
  await expect(verification.getByRole('heading', { name: 'My work dashboard' })).toBeVisible()
  await expect(verification.locator('#active-organization')).toHaveValue('31')
})
