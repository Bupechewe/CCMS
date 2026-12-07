import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, describe, expect, it } from 'vitest'
import { ReferenceCode, Tabs, shortReference, useConfirm } from '.'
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

