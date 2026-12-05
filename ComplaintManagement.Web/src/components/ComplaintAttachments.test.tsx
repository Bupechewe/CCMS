import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import ComplaintAttachments from './ComplaintAttachments'

vi.mock('../api/complaint-attachments', () => ({
  getComplaintAttachments: vi.fn().mockResolvedValue([]),
  uploadComplaintAttachment: vi.fn(),
  downloadComplaintAttachment: vi.fn(),
  deleteComplaintAttachment: vi.fn(),
}))

const scope = { kind: 'public', reference: 'CMP-1', guestToken: 'token' } as const

describe('ComplaintAttachments', () => {
  afterEach(cleanup)

  it('warns anonymous complainants about file names and PDF details, and ties the note to the file field', async () => {
    render(<ComplaintAttachments scope={scope} anonymous />)

    const note = await screen.findByText(/file names are replaced with generic names/i)
    expect(note.textContent).toMatch(/PDF can contain personal details/i)
    expect(screen.getByLabelText(/choose a file/i).getAttribute('aria-describedby')).toContain(note.id)
  })

  it('does not show the anonymity note on ordinary complaints but still says photo details are removed', async () => {
    render(<ComplaintAttachments scope={scope} />)

    expect(await screen.findByText(/hidden details are removed from photos/i)).toBeTruthy()
    expect(screen.queryByText(/file names are replaced/i)).toBeNull()
  })
})
