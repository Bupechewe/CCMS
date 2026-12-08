import { expect, test, type WebSocketRoute } from '@playwright/test'

const reference = 'CMP-00000000000000000000000000000009'
const now = '2026-12-08T10:00:00Z'
const separator = '\u001e'

test('a handler sees a complainant reply arrive and the unread count change', async ({ page }) => {
  const root = '/api/organizations/17/complaints/42'
  let replied = false
  let read = false
  let hub: WebSocketRoute | undefined
  const joined: string[] = []

  const signal = (target: string, ...args: unknown[]) =>
    hub!.send(JSON.stringify({ type: 1, target, arguments: args }) + separator)

  // Stands in for the live hub: the SignalR handshake, joins and signals.
  await page.routeWebSocket(/\/api\/hubs\/live/, (socket) => {
    hub = socket
    socket.onMessage((data) => {
      for (const frame of String(data).split(separator).filter(Boolean)) {
        const message = JSON.parse(frame)
        if (message.protocol) socket.send('{}' + separator)
        else if (message.type === 1) {
          joined.push(message.target)
          socket.send(JSON.stringify({ type: 3, invocationId: message.invocationId }) + separator)
        }
      }
    })
  })

  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/hubs/live/negotiate') return route.fulfill({ json: {
      negotiateVersion: 1, connectionId: 'test', connectionToken: 'test',
      availableTransports: [{ transport: 'WebSockets', transferFormats: ['Text'] }],
    } })
    if (path === '/api/auth/login') return route.fulfill({ json: {
      accessToken: 'staff-session', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 600_000).toISOString(),
      user: { id: 2, email: 'staff@example.invalid', fullName: 'Assigned handler' },
    } })
    if (path === '/api/me') return route.fulfill({ json: { memberships: [{ id: 17, name: 'Service Desk', slug: 'service-desk', role: 'ComplaintHandler' }] } })
    if (path === '/api/me/notifications/unread-count') return route.fulfill({ json: { unreadCount: replied && !read ? 1 : 0 } })
    if (path === '/api/me/notifications') return route.fulfill({ json: { hasMore: false, nextBeforeId: null, items: replied ? [{
      id: 5, eventName: 'New reply from the complainant', available: true, title: 'Service interruption',
      reference, organizationName: 'Service Desk', createdAt: now, readAt: read ? now : null,
    }] : [] } })
    if (path === '/api/me/notifications/5/open') {
      read = true
      return route.fulfill({ json: { id: 5, readAt: now, destination: 'complaint', organizationId: 17, complaintId: 42, reference } })
    }
    if (path.endsWith('/preferences') || path.endsWith('/preferences/'))
      return route.fulfill({ json: { emailEnabled: true, inAppEnabled: true, updatedAt: null } })
    if (path === root) return route.fulfill({ json: {
      id: 42, organizationId: 17, subject: 'Service interruption', description: 'Service is out.',
      status: 'In progress', priority: 'Urgent', publicReference: reference, submittedAt: now,
      assignedToUserId: 2, assignedTo: 'Assigned handler', workflowState: 'Investigating',
      allowedTransitions: [], canWriteStaffMessages: true, canWriteOwnMessages: false, canAssign: false,
    } })
    if (path === root + '/messages') return route.fulfill({ json: replied ? [{
      id: 1, messageType: 'ComplainantResponse', body: 'It is still not working.', createdAt: now, author: 'Complainant',
    }] : [] })
    if (path === root + '/attachments') return route.fulfill({ json: [] })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/complaints/42?organization=17')
  await page.getByLabel('Email address').fill('staff@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()

  await expect(page.getByText('No communication recorded.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Notifications, 0 unread' })).toBeVisible()
  await expect.poll(() => joined).toContain('JoinComplaint')

  // The complainant replies: only bare signals arrive, and the page reads the rest through the API.
  replied = true
  signal('complaintChanged', { organizationId: 17, complaintId: 42 })
  signal('inboxChanged')

  await expect(page.getByText('It is still not working.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Notifications, 1 unread' })).toBeVisible()

  await page.getByRole('link', { name: 'Notifications, 1 unread' }).click()
  await expect(page.getByText('New reply from the complainant')).toBeVisible()
  await expect(page.getByTitle(reference)).toBeVisible()
  await page.getByRole('button', { name: 'Open: New reply from the complainant, Service interruption' }).click()

  await expect(page).toHaveURL(/\/complaints\/42$/)
  await expect(page.getByRole('link', { name: 'Notifications, 0 unread' })).toBeVisible()
})

test('a notification for a complaint that can no longer be seen says so plainly, even with live updates unavailable', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await page.route(/^https?:\/\/[^/]+\/api\//, async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/auth/login') return route.fulfill({ json: {
      accessToken: 'session', tokenType: 'Bearer', expiresAt: new Date(Date.now() + 600_000).toISOString(),
      user: { id: 3, email: 'person@example.invalid', fullName: 'Former handler' },
    } })
    if (path === '/api/me') return route.fulfill({ json: { memberships: [] } })
    if (path === '/api/me/notifications/unread-count') return route.fulfill({ json: { unreadCount: 1 } })
    if (path === '/api/me/notifications') return route.fulfill({ json: { hasMore: false, nextBeforeId: null, items: [{
      id: 6, eventName: 'Complaint update', available: false, title: null, reference: null,
      organizationName: null, createdAt: now, readAt: null,
    }] } })
    if (path === '/api/me/notifications/6/open') return route.fulfill({ json: {
      id: 6, readAt: now, destination: 'unavailable', organizationId: null, complaintId: null, reference: null,
    } })
    if (path === '/api/me/notifications/preferences')
      return route.fulfill({ json: { emailEnabled: true, inAppEnabled: true, updatedAt: null } })
    return route.fulfill({ status: 404 })
  })

  await page.goto('/notifications')
  await page.getByLabel('Email address').fill('person@example.invalid')
  await page.getByLabel('Password', { exact: true }).fill('test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()

  await page.getByRole('button', { name: 'Open: Complaint update' }).click()
  await expect(page.getByRole('alert')).toHaveText('This complaint is no longer available to you.')
  await expect(page).toHaveURL(/\/notifications$/)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
})
