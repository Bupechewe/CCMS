import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

test.use({ timezoneId: 'Africa/Lusaka' })

const apiUrl = /^https?:\/\/[^/]+\/api\//
const now = '2026-12-08T08:00:00Z'
const person = { id: 31, fullName: 'Chanda Mwale', email: 'chanda@example.invalid', isPlatformAdmin: false, mustChangePassword: false }

const session = (user: object = person) => ({
  accessToken: 'access', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 1_800_000).toISOString(), user,
})

const me = (memberships: object[] = []) => ({
  ...person, isActive: true, emailConfirmed: true, memberships, suspendedOrganizations: [],
})

const legal = (version: number, kind = 'terms') => ({
  kind, versionKey: `platform:${version}`, version, body: `## Using CCMS\n\nWording of version ${version}.`,
  isDraft: true, confirmedOn: null, organizationName: null, suspensionNotice: 'Data may be kept longer during a suspension.',
})

async function signIn(page: Page) {
  await page.getByLabel('Email address').fill(person.email)
  await page.getByLabel('Password', { exact: true }).fill('Original1!')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
}

async function expectAccessible(page: Page) {
  // Entry animations fade text in, which would be measured as low contrast.
  await page.evaluate(() => Promise.all(document.getAnimations()
    .filter((animation) => animation.effect?.getComputedTiming().iterations !== Infinity)
    .map((animation) => animation.finished)))
  // The initials on the existing account menu button differ from its label; that button predates these screens.
  const scan = new AxeBuilder({ page }).exclude('button[aria-label="Account menu"]')
  expect((await scan.analyze()).violations).toEqual([])
}

const fitsTheScreen = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)

test('registration needs the current terms, which can be read first', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 780 })
  let version = 1
  const sent: Array<Record<string, unknown>> = []
  await page.route(apiUrl, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/public/legal/terms') return route.fulfill({ json: legal(version) })
    if (path === '/api/public/legal/privacy') return route.fulfill({ json: legal(version, 'privacy') })
    if (path === '/api/auth/register') {
      const body = request.postDataJSON()
      sent.push(body)
      if (body.acceptedTerms !== `platform:${version}`)
        return route.fulfill({ status: 400, json: { message: 'Check the form.', errors: { acceptedTerms: ['Accept the current terms.'] } } })
      return route.fulfill({ status: 201, json: { email: person.email, message: 'Check your email.', emailConfirmed: false } })
    }
    return route.fulfill({ status: 404 })
  })

  await page.goto('/register')
  await page.getByRole('navigation', { name: 'Legal' }).getByRole('link', { name: 'Terms' }).click()
  await expect(page.getByRole('heading', { name: 'Terms of use', level: 1 })).toBeVisible()
  await expect(page.getByText('Draft. This is placeholder wording')).toBeVisible()
  await expect(page.getByText('Data may be kept longer during a suspension.')).toBeVisible()
  await expectAccessible(page)
  expect(await fitsTheScreen(page)).toBe(true)

  await page.goto('/register')
  await page.getByLabel('Full name').fill(person.fullName)
  await page.getByLabel('Email address').fill(person.email)
  await page.getByLabel('Password', { exact: true }).fill('SecurePass!2026')
  await page.getByLabel('Confirm password').fill('SecurePass!2026')
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByText('Accept the terms to create an account.')).toBeVisible()
  expect(sent).toHaveLength(0)
  await expectAccessible(page)

  // New terms are published while the form is open.
  const box = page.getByRole('checkbox', { name: /I agree to the terms/ })
  await box.check()
  version = 2
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByText('The terms have changed. Read them and tick the box again.')).toBeVisible()
  await expect(box).not.toBeChecked()

  await box.check()
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('heading', { name: 'Verify your email' })).toBeVisible()
  expect(sent.map((body) => body.acceptedTerms)).toEqual(['platform:1', 'platform:2'])
})

test('new terms block the app until they are accepted, at sign-in or during a session', async ({ page }) => {
  let version = 2
  let accepted = false
  let publishedAgain = false
  const acceptances: unknown[] = []
  await page.route(apiUrl, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: session({ ...person, termsAcceptanceRequired: true }) })
    if (path === '/api/me/terms') return route.fulfill({ json: accepted ? [] : [legal(version)] })
    if (path === '/api/me/terms/accept') {
      acceptances.push(request.postDataJSON())
      accepted = true
      publishedAgain = false
      return route.fulfill({ status: 204 })
    }
    // Only the account page's own request is refused the second time, so the moment is known.
    if (publishedAgain && path === '/api/me/backup-codes')
      return route.fulfill({ status: 403, json: { code: 'terms_acceptance_required' } })
    if (!accepted && !publishedAgain) return route.fulfill({ status: 403, json: { code: 'terms_acceptance_required' } })
    if (path === '/api/me') return route.fulfill({ json: me() })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await signIn(page)
  const dialog = page.getByRole('dialog', { name: 'The terms have changed' })
  await expect(dialog.getByText('Wording of version 2.')).toBeVisible()
  await page.keyboard.press('Escape')
  await page.keyboard.press('Escape')
  await expect(dialog).toBeVisible()
  await expect(page.getByRole('navigation', { name: 'Main navigation' })).toHaveCount(0)
  await expectAccessible(page)

  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: 'Accept and continue' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByRole('navigation', { name: 'Main navigation' })).toBeAttached()

  // Something is unaccepted mid-session, such as the terms of an organization just joined: the next refusal asks.
  version = 3
  accepted = false
  publishedAgain = true
  await page.getByRole('button', { name: 'Account menu' }).click()
  await page.getByRole('button', { name: 'Account', exact: true }).click()
  await expect(dialog.getByText('Wording of version 3.')).toBeVisible()
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: 'Accept and continue' }).click()
  await expect(dialog).toHaveCount(0)
  expect(acceptances).toEqual([{ versionKeys: ['platform:2'] }, { versionKeys: ['platform:3'] }])
})

test('an account can be set for deletion and then kept', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 780 })
  let blocked = true
  let pending = false
  await page.route(apiUrl, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/auth/login') {
      return pending
        ? route.fulfill({ status: 403, json: { code: 'deletion_pending', message: 'This account is set to be deleted on 7 January 2027.', cancelBy: now } })
        : route.fulfill({ json: session() })
    }
    if (path === '/api/auth/cancel-deletion') {
      pending = false
      return route.fulfill({ json: { message: 'Your account is kept.' } })
    }
    if (path === '/api/me') return route.fulfill({ json: me() })
    if (path === '/api/me/backup-codes') return route.fulfill({ json: { remaining: 8, createdAt: now } })
    if (path === '/api/me/checklist') return route.fulfill({ json: [] })
    if (path === '/api/me/deletion' && request.method() === 'GET') {
      return route.fulfill({ json: { graceDays: 30, blockers: blocked ? [{
        code: 'organization_owner', message: 'Transfer ownership of Campus Services first.',
        organizationName: 'Campus Services', complaintReferences: [],
      }] : [] } })
    }
    if (path === '/api/me/deletion') {
      expect(request.postDataJSON()).toEqual({ currentPassword: 'Original1!' })
      pending = true
      return route.fulfill({ json: { message: 'Your account will be deleted. Sign in within 30 days to cancel.', cancelBy: now } })
    }
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await signIn(page)
  await page.getByRole('button', { name: 'Account menu' }).click()
  await page.getByRole('button', { name: 'Account', exact: true }).click()

  const duties = page.getByRole('list', { name: 'Duties to hand over' })
  await expect(duties).toContainText('Transfer ownership of Campus Services first.')
  await expect(page.getByRole('button', { name: 'Delete my account' })).toHaveCount(0)
  blocked = false
  await page.getByRole('button', { name: 'Check again' }).click()

  await page.getByLabel('Password to confirm deletion').fill('Original1!')
  await expectAccessible(page)
  expect(await fitsTheScreen(page)).toBe(true)
  await page.getByRole('button', { name: 'Delete my account' }).click()
  await page.getByRole('dialog', { name: 'Delete your account?' }).getByRole('button', { name: 'Delete my account' }).click()

  await expect(page).toHaveURL(/\/login$/)
  await expect(page.getByText('Sign in within 30 days to cancel.')).toBeVisible()
  await signIn(page)
  await expect(page.getByRole('alert')).toContainText('set to be deleted on 7 January 2027')
  await page.getByRole('button', { name: 'Cancel deletion and sign in' }).click()
  await expect(page).not.toHaveURL(/\/login$/)
  expect(pending).toBe(false)
})

test('an administrator follows the checklist, publishes terms and exports a report', async ({ page }) => {
  const membership = { id: 4, name: 'Campus Services', slug: 'campus', role: 'OrganizationAdministrator' }
  const dismissed: string[] = []
  let published: unknown
  let refuseExport = false
  const exported: string[] = []
  await page.route(apiUrl, async (route) => {
    const request = route.request()
    const url = new URL(request.url())
    const path = url.pathname
    if (path === '/api/auth/login') return route.fulfill({ json: session() })
    if (path === '/api/me') return route.fulfill({ json: me([membership]) })
    if (path === '/api/me/checklist') return route.fulfill({ json: [{
      role: 'organization-admin', title: 'Set up your organization', dismissed: dismissed.length > 0,
      steps: [{ key: 'confirm-legal-text', title: 'Confirm your legal text', help: 'Replace the draft wording.', done: false, manual: false }],
    }] })
    if (path === '/api/me/checklist/organization-admin/dismiss') {
      dismissed.push('organization-admin')
      return route.fulfill({ status: 204 })
    }
    if (path === '/api/organizations/4/legal') return route.fulfill({ json: { terms: legal(1), privacy: legal(1, 'privacy'), history: [] } })
    if (path === '/api/organizations/4/legal/terms') {
      published = request.postDataJSON()
      return route.fulfill({ status: 201, json: {} })
    }
    if (path === '/api/organizations/4/reports/export') {
      exported.push(url.searchParams.get('format')!)
      return refuseExport
        ? route.fulfill({ status: 403, json: { message: 'Not allowed.' } })
        : route.fulfill({ body: 'file', contentType: 'application/pdf' })
    }
    if (path.endsWith('/reports/summary')) return route.fulfill({ json: {
      organizationId: 4, asOf: now, from: '2026-11-09', to: '2026-12-08', timeZone: 'Africa/Lusaka', definition: 'Selected.',
      totalComplaints: 0, openComplaints: 0, unassignedComplaints: 0, currentlyResolvedComplaints: 0,
      currentlyClosedComplaints: 0, everResolvedComplaints: 0, reopenedComplaints: 0,
      slaPerformance: { response: { compliancePercent: null }, resolution: { compliancePercent: null }, averageHoursToFirstResponse: null },
      resolutionPerformance: { averageHoursToFirstResolution: null, medianHoursToFirstResolution: null },
      dailySubmissionTrend: [], byStatus: [], byPriority: [], byDepartment: [], byCategory: [], handlerWorkload: [],
    } })
    if (path.endsWith('/reports/filters')) return route.fulfill({ json: {
      departments: [], categories: [], handlers: [], priorities: [], statuses: [],
    } })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Set up your organization' })).toBeVisible()
  await expect(page.getByText('0 of 1 done')).toBeVisible()
  await page.getByRole('link', { name: 'Confirm your legal text' }).click()

  await expect(page.getByRole('heading', { name: 'Legal text', level: 1 })).toBeVisible()
  await expect(page.getByText('Nothing published yet')).toBeVisible()
  const publish = page.getByRole('button', { name: 'Publish terms of use' })
  await expect(publish).toBeDisabled()
  const wording = 'Our own terms for people who use the Campus Services complaint portal.'
  await page.getByLabel('Terms of use text').fill(wording)
  await page.getByRole('checkbox', { name: /agreed these terms of use/ }).check()
  await expectAccessible(page)
  await publish.click()
  await page.getByRole('dialog').getByRole('button', { name: 'Publish' }).click()
  await expect(page.getByText('Terms of use published.')).toBeVisible()
  expect(published).toEqual({ body: wording, confirmed: true, basedOnVersion: 0 })

  const navigation = page.getByRole('navigation', { name: 'Main navigation' })
  await navigation.getByRole('link', { name: 'Dashboard' }).click()
  await page.getByRole('button', { name: 'Hide Set up your organization' }).click()
  await expect(page.getByRole('heading', { name: 'Set up your organization' })).toHaveCount(0)

  await navigation.getByRole('link', { name: 'Reports', exact: true }).click()
  const download = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Export PDF' }).click()
  expect((await download).suggestedFilename()).toBe('complaint-report-2026-11-09-to-2026-12-08.pdf')
  await expect(page.getByText('Your report is ready.')).toBeVisible()

  refuseExport = true
  await page.getByRole('button', { name: 'Export Excel' }).click()
  await expect(page.getByText('Your role does not allow exporting this report.')).toBeVisible()
  expect(exported).toEqual(['pdf', 'xlsx'])
})
