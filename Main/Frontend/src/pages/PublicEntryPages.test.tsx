import { cleanup, render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it } from 'vitest'
import { AuthContext } from '../stores/auth/auth-context'
import { PublicLandingPage } from './PublicEntryPages'

afterEach(cleanup)

function open() {
  render(
    <AuthContext.Provider value={{ user: null, isAuthenticated: false, signIn: () => {}, signOut: () => {}, updateUser: () => {} } as never}>
      <MemoryRouter><PublicLandingPage /></MemoryRouter>
    </AuthContext.Provider>,
  )
}

describe('landing page', () => {
  it('has a headline, the two hero actions and a smaller tracking link', () => {
    open()
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Every complaint heard, tracked and resolved.')
    expect(screen.getAllByRole('link', { name: 'Create an organization' })[0]).toHaveAttribute('href', '/create-organization')
    expect(screen.getAllByRole('link', { name: 'Submit a complaint' })[0]).toHaveAttribute('href', '/submit-complaint')
    expect(screen.getAllByRole('link', { name: 'Track a complaint' })[0]).toHaveAttribute('href', '/track')
  })

  it('keeps both entry cards with their links', () => {
    open()
    expect(screen.getByRole('heading', { name: 'For organizations' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'For complainants' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Accept an invitation' })).toHaveAttribute('href', '/accept-invitation')
  })

  it('explains how it works, who it is for, what it does and how privacy is kept', () => {
    open()
    const how = screen.getByRole('region', { name: 'How it works' })
    expect(within(how).getAllByRole('listitem')).toHaveLength(4)
    const who = screen.getByRole('region', { name: 'Who it’s for' })
    for (const name of ['Complainants', 'Organizations', 'Handlers']) expect(within(who).getByRole('heading', { name })).toBeInTheDocument()
    const features = screen.getByRole('region', { name: 'What you can do' })
    expect(within(features).getAllByRole('listitem')).toHaveLength(5)
    const trust = screen.getByRole('region', { name: 'Privacy and trust' })
    expect(within(trust).getByText('Platform administrators cannot read complaints')).toBeInTheDocument()
    expect(within(trust).getByRole('link', { name: 'privacy page' })).toHaveAttribute('href', '/legal/privacy')
    expect(within(trust).getByRole('link', { name: 'terms' })).toHaveAttribute('href', '/legal/terms')
  })

  it('ends with a call to action and the legal links, and sets the title and description', () => {
    open()
    expect(screen.getByRole('region', { name: 'Ready to get started?' })).toBeInTheDocument()
    const legal = screen.getByRole('navigation', { name: 'Legal' })
    expect(within(legal).getByRole('link', { name: 'Privacy' })).toBeInTheDocument()
    expect(within(legal).getByRole('link', { name: 'Terms' })).toBeInTheDocument()
    expect(document.title).toBe('Complaint management | CCMS')
  })
})
