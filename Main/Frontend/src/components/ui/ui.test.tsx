import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AxiosError } from 'axios'
import { ErrorBoundary, Skeleton, ToastProvider, canRetry, failureKind, failureMessage, ReferenceCode, Tabs, shortReference, useConfirm, useToast } from '.'
import { zoneDate } from '../../config/timeZone'

afterEach(cleanup)

function Harness() {
  const [value, setValue] = useState('a')
  return <Tabs label="Sections" value={value} onChange={setValue} tabs={[{ id: 'a', label: 'One' }, { id: 'b', label: 'Two' }, { id: 'c', label: 'Three' }]} />
}

describe('Tabs', () => {
  it('moves selection with the arrow keys and wraps around', async () => {
    render(<Harness />)
    await userEvent.click(screen.getByRole('tab', { name: 'One' }))
    await userEvent.keyboard('{ArrowRight}')
    expect(screen.getByRole('tab', { name: 'Two' }).getAttribute('aria-selected')).toBe('true')
    await userEvent.keyboard('{ArrowLeft}{ArrowLeft}')
    expect(screen.getByRole('tab', { name: 'Three' }).getAttribute('aria-selected')).toBe('true')
  })
})

describe('references', () => {
  it('shortens long references and keeps short ones', () => {
    expect(shortReference('CMP-3F9A0C41D2B84E7A9F10C3D5E6A7B8C9')).toBe('CMP-3F9A…B8C9')
    expect(shortReference('CMP-0042')).toBe('CMP-0042')
  })

  it('offers a Copy button that names the full reference', () => {
    render(<ReferenceCode reference="CMP-3F9A0C41D2B84E7A9F10C3D5E6A7B8C9" />)
    expect(screen.getByRole('button', { name: 'Copy reference CMP-3F9A0C41D2B84E7A9F10C3D5E6A7B8C9' })).toBeTruthy()
  })
})

describe('time zone', () => {
  it('uses the calendar date in the zone, not in UTC', () => {
    const lateEveningUtc = new Date('2026-12-07T23:30:00Z')
    expect(zoneDate(0, 'Africa/Lusaka', lateEveningUtc)).toBe('2026-12-08')
    expect(zoneDate(0, 'UTC', lateEveningUtc)).toBe('2026-12-07')
    expect(zoneDate(29, 'Africa/Lusaka', lateEveningUtc)).toBe('2026-11-09')
  })
})

function Ask({ onAnswer }: { onAnswer: (answer: boolean) => void }) {
  const confirm = useConfirm()
  return <button type="button" onClick={() => void confirm({ title: 'Delete it?', message: 'Gone for good.', confirmLabel: 'Delete', destructive: true }).then(onAnswer)}>Ask</button>
}

describe('ConfirmProvider', () => {
  it('resolves false without a provider', async () => {
    let answer: boolean | undefined
    render(<Ask onAnswer={(value) => { answer = value }} />)
    await userEvent.click(screen.getByRole('button', { name: 'Ask' }))
    await Promise.resolve()
    expect(answer).toBe(false)
  })
})


function failure(status?: number) {
  const error = new AxiosError('failed')
  if (status) error.response = { status, data: null, statusText: '', headers: {}, config: { headers: {} } as never }
  return error
}

describe('failures', () => {
  it('tells network, access, missing and server problems apart', () => {
    expect(failureKind(failure())).toBe('network')
    expect(failureKind(failure(401))).toBe('session')
    expect(failureKind(failure(403))).toBe('access')
    expect(failureKind(failure(404))).toBe('not-found')
    expect(failureKind(failure(503))).toBe('server')
    expect(failureKind(new Error('x'))).toBe('other')
  })

  it('offers Retry only when trying again can help', () => {
    expect(canRetry(failure())).toBe(true)
    expect(canRetry(failure(500))).toBe(true)
    expect(canRetry(failure(403))).toBe(false)
    expect(failureMessage(new Error('x'), 'Fallback text')).toBe('Fallback text')
    expect(failureMessage(failure(403), 'Fallback text')).not.toBe('Fallback text')
  })
})

describe('Skeleton', () => {
  it('announces what is loading', () => {
    render(<Skeleton label="Loading complaints…" />)
    expect(screen.getByRole('status').textContent).toContain('Loading complaints…')
  })
})

function Say() {
  const toast = useToast()
  return <button type="button" onClick={() => toast.success('Saved it.')}>Say</button>
}

describe('ToastProvider', () => {
  it('shows a message and lets it be dismissed', async () => {
    render(<ToastProvider><Say /></ToastProvider>)
    await userEvent.click(screen.getByRole('button', { name: 'Say' }))
    expect(screen.getByText('Saved it.')).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: 'Dismiss message' }))
    expect(screen.queryByText('Saved it.')).toBeNull()
  })
})

function Boom(): never {
  throw new Error('boom')
}

describe('ErrorBoundary', () => {
  it('shows the fallback instead of a blank page', () => {
    const quiet = vi.spyOn(console, 'error').mockImplementation(() => undefined)
    render(<ErrorBoundary fallback={<p>Fallback shown</p>}><Boom /></ErrorBoundary>)
    expect(screen.getByText('Fallback shown')).toBeTruthy()
    quiet.mockRestore()
  })
})
