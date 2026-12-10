import { expect, test } from '@playwright/test'
import type { WorkflowDefinition, WorkflowDraft } from '../src/api/workflows'

const loginResponse = {
  accessToken: 'test-session',
  expiresAt: new Date(Date.now() + 600_000).toISOString(),
  tokenType: 'Bearer',
  user: { id: 2, email: 'owner@example.invalid', fullName: 'Owner' },
}

test('a first-time owner creates a workspace, publishes a custom workflow, and invites a handler', async ({ page }) => {
  const membership = {
    id: 17, name: 'Service Desk', slug: 'service-desk', role: 'Owner',
    joinedAt: '2026-11-23T08:00:00Z', allowRegisteredSubmissions: true,
  }
  const root = '/api/organizations/17'
  const portal = '/api/public/organizations/service-desk'
  let hasOrganization = false
  let workflow: WorkflowDefinition | undefined
  let invite: { email: string; role: string } | undefined

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    const method = request.method()
    if (path === '/api/auth/login') return route.fulfill({ json: loginResponse })
    if (path === '/api/me/complaints') return route.fulfill({ json: {
      items: [], recentReplies: [], total: 0, closed: 0, resolved: 0, awaitingReply: 0, page: 1, hasMore: false,
    } })
    if (path === '/api/me') return route.fulfill({ json: { ...loginResponse.user, memberships: hasOrganization ? [membership] : [] } })
    if (path === '/api/organizations' && method === 'POST') {
      expect(request.postDataJSON()).toEqual({ name: 'Service Desk', slug: 'service-desk' })
      hasOrganization = true
      return route.fulfill({ status: 201, json: membership })
    }
    if (path === root + '/workflows') return route.fulfill({ json: workflow ? [workflow] : [] })
    if (path === root + '/workflows/publish') {
      const graph = request.postDataJSON() as WorkflowDraft & { expectedIntakeWorkflowId: number | null; useStandard: boolean }
      expect(graph.expectedIntakeWorkflowId).toBeNull()
      expect(graph.useStandard).toBe(false)
      expect(graph.states.find((state) => state.isInitial)?.name).toBe('Intake desk')
      workflow = {
        id: 4, name: graph.name, createdAt: '2026-11-23T08:00:00Z', isCurrentIntake: true, isActive: true,
        states: graph.states.map((state, index) => ({ ...state, id: index + 1, code: state.key, isFinal: false, displayOrder: index })),
        transitions: [{ id: 1, name: 'Resolve', fromStateId: 1, toStateId: 2, fromState: 'Intake desk', toState: 'Resolved' }],
      }
      return route.fulfill({ status: 201, json: { id: workflow.id, name: workflow.name, initialState: 'Intake desk' } })
    }
    if (path === root + '/complaint-submission-settings') {
      return route.fulfill({ json: { allowRegisteredSubmissions: true, allowGuestSubmissions: false } })
    }
    if (path === root + '/categories' || path === root + '/departments' || path === root + '/members') {
      return route.fulfill({ json: [] })
    }
    if (path === root + '/invitations') {
      if (method === 'POST') {
        invite = request.postDataJSON()
        expect(invite).toEqual({ email: 'handler@example.invalid', role: 'ComplaintHandler' })
        return route.fulfill({ status: 202, json: {} })
      }
      return route.fulfill({ json: invite ? [{ ...invite, id: 1, status: 'Pending', expiresAt: '2026-11-30T08:00:00Z' }] : [] })
    }
    if (path === portal + '/submission-options') return route.fulfill({ json: {
      name: membership.name, allowRegisteredSubmissions: true, allowGuestSubmissions: false,
    } })
    if (path === portal + '/categories' || path === portal + '/departments') return route.fulfill({ json: { items: [] } })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/login')
  await page.getByLabel('Email address').fill('owner@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('link', { name: 'Create an organization' }).first().click()
  await page.getByLabel('Organization name').fill('Service Desk')
  await expect(page.getByLabel('Public portal address')).toHaveValue('service-desk')
  await page.getByRole('button', { name: 'Create organization' }).click()
  await expect(page.getByRole('heading', { name: 'Organization setup' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Manage configuration' })).toHaveAttribute('href', '/settings/configuration')

  await page.getByRole('link', { name: 'Set up workflow' }).click()
  await page.getByRole('button', { name: 'Design a custom workflow' }).click()
  await page.getByLabel('Workflow name').fill('Service workflow')
  await page.getByLabel('State 1 name').fill('Intake desk')
  await page.getByRole('button', { name: 'Review publication' }).click()
  await expect(page.getByRole('heading', { name: 'Confirm publication' })).toBeVisible()
  await page.getByRole('button', { name: 'Publish workflow' }).click()
  await expect(page.getByText('Service workflow was published. New complaints will start in Intake desk.')).toBeVisible()

  await page.getByRole('link', { name: 'Back to organization setup' }).click()
  await expect(page.getByText('Starts in Intake desk.')).toBeVisible()
  await page.getByRole('link', { name: 'Invite a handler' }).click()
  await page.getByLabel('Email address').fill('handler@example.invalid')
  await page.getByRole('button', { name: 'Send invitation' }).click()
  await expect(page.getByText('handler@example.invalid')).toBeVisible()
  await expect(page.getByText(/Complaint handler · Pending/)).toBeVisible()

  await page.getByRole('link', { name: 'Organization setup' }).click()
  await page.getByRole('link', { name: 'View public portal' }).click()
  await expect(page.getByRole('heading', { name: 'Submit a complaint' })).toBeVisible()
})

test('a signed-out invitee can sign in and use the invitation without reopening it', async ({ page }) => {
  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: loginResponse })
    if (path === '/api/public/invitations/preview') return route.fulfill({ json: {
      organization: 'Service Desk', role: 'ComplaintHandler', expiresAt: new Date(Date.now() + 600_000).toISOString(),
      matchesAccount: request.headers().authorization ? true : null,
    } })
    if (path === '/api/organizations/invitations/accept') {
      expect(request.postDataJSON()).toEqual({ token: 'test-invitation' })
      return route.fulfill({ json: {
        message: 'Invitation accepted.', organizationId: 17, role: 'ComplaintHandler',
      } })
    }
    return route.fulfill({ status: 404 })
  })
  await page.goto('/accept-invitation#token=test-invitation')
  await page.getByRole('button', { name: 'Sign in to accept' }).click()
  await page.getByLabel('Email address').fill('owner@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('button', { name: 'Accept invitation' }).click()
  await expect(page.getByText('Invitation accepted.')).toBeVisible()
  await expect(page).toHaveURL(/\/accept-invitation$/)
})
