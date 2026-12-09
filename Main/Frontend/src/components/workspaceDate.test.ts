import { describe, expect, it } from 'vitest'
import { formatWorkspaceDate, parseWorkspaceDate } from './workspaceDate'
import complaintDetail from '../pages/ComplaintDetailPage.tsx?raw'
import notifications from '../pages/NotificationsPage.tsx?raw'
import confirmation from '../pages/PublicComplaintConfirmationPage.tsx?raw'

describe('times from the API', () => {
  it('reads a time without a zone as UTC and shows it in Lusaka time', () => {
    expect(parseWorkspaceDate('2026-12-08T13:17:25.1890668').toISOString()).toBe('2026-12-08T13:17:25.189Z')
    expect(parseWorkspaceDate('2026-12-08T13:17:25Z').toISOString()).toBe('2026-12-08T13:17:25.000Z')
    expect(formatWorkspaceDate('2026-12-08T23:30:00', true)).toMatch(/9.*1:30|1:30.*9|01:30/)
  })

  // These screens once read the value as the browser's local time, two hours early in Lusaka.
  it.each([['complaint page', complaintDetail], ['notifications', notifications], ['confirmation', confirmation]])(
    'the %s uses the shared reading', (_, source) => {
      expect(source).not.toMatch(/new Date\((value|result\.)/)
    })
})
