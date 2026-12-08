import { expect, test } from '@playwright/test'

test('registered complainant signs in from a registered-only portal and tracks their case', async ({ page }) => {
  const reference = 'CMP-00000000000000000000000000000001'
  const submittedAt = '2026-11-23T08:00:00Z'
  const portalPath = '/api/public/organizations/example'

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname

    if (path === portalPath + '/submission-options') {
      await route.fulfill({ json: { name: 'Example organization', allowRegisteredSubmissions: true, allowGuestSubmissions: false, termsVersion: 'platform:1' } })
    } else if (path === portalPath + '/categories' || path === portalPath + '/departments') {
      await route.fulfill({ json: { items: [] } })
    } else if (path === '/api/auth/login') {
      await route.fulfill({
        json: {
          accessToken: 'test-session',
          tokenType: 'Bearer',
          expiresAt: new Date(Date.now() + 60_000).toISOString(),
          user: { id: 1, email: 'reporter@example.invalid', fullName: 'Reporter' },
        },
      })
    } else if (path === portalPath + '/complaints') {
      expect(request.headers().authorization).toBe('Bearer test-session')
      expect(request.postDataJSON()).toEqual({
        submissionMode: 'registered',
        subject: 'Streetlight outage',
        description: 'The light outside the hall is out.',
        categoryId: null,
        departmentId: null,
        acceptedTerms: 'platform:1',
      })
      await route.fulfill({ status: 201, json: {
        reference,
        organization: 'Example organization',
        status: 'Submitted',
        submittedAt,
        guestAccessToken: null,
      } })
    } else if (path === `/api/public/complaints/${reference}/timeline`) {
      expect(request.headers().authorization).toBe('Bearer test-session')
      await route.fulfill({ json: {
        subject: 'Streetlight outage', status: 'Resolved', submittedAt, nextCursor: null,
        items: [{ kind: 'PublicReply', body: 'The light was repaired.', occurredAt: submittedAt }],
      } })
    } else if (path === `/api/public/complaints/${reference}/attachments`) {
      expect(request.headers().authorization).toBe('Bearer test-session')
      await route.fulfill({ json: [] })
    } else {
      await route.fulfill({ status: 404 })
    }
  })

  await page.goto('/public/organizations/example')
  await expect(page.getByText('Submit a complaint to Example organization.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Guest', exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Submit complaint' })).toBeDisabled()
  await page.getByRole('link', { name: 'Sign in' }).click()
  await page.getByLabel('Email address').fill('reporter@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page).toHaveURL(/\/public\/organizations\/example$/)

  await page.getByLabel('Subject', { exact: true }).fill('Streetlight outage')
  await page.getByLabel('Description', { exact: true }).fill('The light outside the hall is out.')
  await page.getByRole('checkbox', { name: /I agree to the terms/ }).check()
  await page.getByRole('button', { name: 'Submit complaint' }).click()
  await page.getByRole('link', { name: 'Track complaint' }).click()
  await expect(page.getByText('Resolved', { exact: true })).toBeVisible()
  await expect(page.getByText('The light was repaired.')).toBeVisible()
  await expect(page.getByLabel('Tracking credential')).toHaveCount(0)
})
