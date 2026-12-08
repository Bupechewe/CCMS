import { expect, test } from '@playwright/test'

test('anonymous intake omits identity and returns a reusable private mailbox', async ({ page }) => {
  const reference = 'CMP-00000000000000000000000000000008'
  const credential = 'anonymous-test-tracking-credential'
  const portal = '/api/public/organizations/example'
  const complaint = '/api/public/complaints/' + reference
  const submittedAt = '2026-11-23T10:00:00Z'
  const items: { kind: string; status: string | null; body: string | null; occurredAt: string }[] = [
    { kind: 'PublicReply', status: null, body: 'Could you tell us when this happened?', occurredAt: submittedAt },
  ]
  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === portal + '/submission-options') return route.fulfill({ json: {
      name: 'Example', allowRegisteredSubmissions: false, allowGuestSubmissions: false,
      allowAnonymousSubmissions: true, anonymousRetentionDays: 90, termsVersion: 'platform:1',
    } })
    if (path === portal + '/categories' || path === portal + '/departments') return route.fulfill({ json: { items: [] } })
    if (path === portal + '/complaints') {
      expect(request.postDataJSON()).toEqual({
        subject: 'Access concern', description: 'Please investigate.', categoryId: null, departmentId: null,
        submissionMode: 'anonymous', acceptedTerms: 'platform:1',
      })
      expect(request.headers().authorization).toBeUndefined()
      return route.fulfill({ status: 201, json: {
        reference, organization: 'Example', submittedAt, guestAccessToken: credential,
        guestAccessExpiresAt: '2026-12-23T10:00:00Z',
      } })
    }
    if (!path.startsWith(complaint) || request.headers()['x-guest-access-token'] !== credential)
      return route.fulfill({ status: 404 })
    if (path.endsWith('/timeline')) return route.fulfill({ json: {
      subject: 'Access concern', status: 'Submitted', submittedAt, items, nextCursor: null,
    } })
    if (path.endsWith('/attachments')) return route.fulfill({ json: [] })
    if (path.endsWith('/messages')) {
      const { body } = request.postDataJSON()
      items.unshift({ kind: 'ComplainantResponse', status: null, body, occurredAt: submittedAt })
      return route.fulfill({ status: 201, json: { messageType: 'ComplainantResponse', body, createdAt: submittedAt } })
    }
    return route.fulfill({ status: 404 })
  })

  await page.goto('/public/organizations/example')
  await expect(page.getByRole('heading', { name: 'Anonymous reporting privacy' })).toBeVisible()
  await expect(page.getByLabel('Your name')).toHaveCount(0)
  await expect(page.getByLabel('Email address')).toHaveCount(0)
  await page.getByLabel('Subject', { exact: true }).fill('Access concern')
  await page.getByLabel('Description', { exact: true }).fill('Please investigate.')
  await page.getByRole('checkbox', { name: /I agree to the terms/ }).check()
  await page.getByRole('button', { name: 'Submit complaint' }).click()
  await expect(page.getByText(credential, { exact: true })).toBeVisible()
  expect(await page.evaluate(() => JSON.stringify(history.state))).not.toContain(credential)
  await page.getByRole('link', { name: 'Track complaint', exact: true }).click()
  await expect(page.getByText('Could you tell us when this happened?')).toBeVisible()
  await page.getByLabel('Additional information').fill('Monday morning.')
  await page.getByRole('button', { name: 'Send response' }).click()
  await expect(page.getByText('Monday morning.')).toBeVisible()

  await page.goto('/track')
  await page.getByLabel('Complaint reference').fill(reference)
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page.getByText('Monday morning.')).toHaveCount(0)
  await page.getByLabel('Tracking credential').fill(credential)
  await page.getByRole('button', { name: 'View complaint' }).click()
  await expect(page.getByText('Monday morning.')).toBeVisible()
})
