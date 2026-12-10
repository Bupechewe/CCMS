import { useEffect, useRef, useState } from 'react'
import {
  Building2, ChevronDown, HeartPulse, LayoutDashboard, LogOut, Menu as MenuIcon, ScrollText, Settings,
  ShieldCheck, UserCog, UserRound, Users, X,
} from 'lucide-react'
import { Navigate, NavLink, Route, Routes, useLocation, useNavigate } from 'react-router'
import { ErrorBoundary, Menu } from '../../components/ui'
import { FirstUseChecklist } from '../../components/FirstUseChecklist'
import { LegalLinks } from '../../components/LegalLinks'
import { useAuth } from '../../stores/auth/useAuth'
import { useConfirmedSignOut } from '../auth/useConfirmedSignOut'
import AccountPage from '../../pages/AccountPage'
import ErrorPage from '../../pages/ErrorPage'
import AdminAccountPage from '../../pages/admin/AdminAccountPage'
import AdminAccountsPage from '../../pages/admin/AdminAccountsPage'
import AdminAuditPage from '../../pages/admin/AdminAuditPage'
import AdminHealthPage from '../../pages/admin/AdminHealthPage'
import AdminOrganizationPage from '../../pages/admin/AdminOrganizationPage'
import AdminOrganizationsPage from '../../pages/admin/AdminOrganizationsPage'
import AdminOverviewPage from '../../pages/admin/AdminOverviewPage'
import PlatformAdminsPage from '../../pages/admin/PlatformAdminsPage'

const adminNavigation = [
  { to: '/admin/overview', label: 'Overview', icon: LayoutDashboard },
  { to: '/admin/accounts', label: 'Accounts', icon: Users },
  { to: '/admin/organizations', label: 'Organizations', icon: Building2 },
  { to: '/admin/admins', label: 'Administrators', icon: UserCog },
  { to: '/admin/audit', label: 'Audit', icon: ScrollText },
  { to: '/admin/health', label: 'Health', icon: HeartPulse },
  { to: '/admin/account', label: 'My account', icon: UserRound },
]

/** The whole app for a platform administration account. It never loads organization or complaint data. */
export default function AdminShell() {
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const { user } = useAuth()
  const { state, signOutEverywhere } = useConfirmedSignOut()
  const [menuOpen, setMenuOpen] = useState(false)
  const menuButton = useRef<HTMLButtonElement>(null)
  const closeButton = useRef<HTMLButtonElement>(null)
  const panel = useRef<HTMLElement>(null)
  const wasOpen = useRef(false)

  // The phone drawer takes focus when it opens, closes on Escape and hands focus back.
  useEffect(() => {
    if (!menuOpen) {
      if (wasOpen.current) menuButton.current?.focus()
      wasOpen.current = false
      return
    }
    wasOpen.current = true
    // A wider window shows the panel permanently, so the page behind must not stay unusable.
    const wide = window.matchMedia?.('(min-width: 64rem)')
    const closeWhenWide = () => { if (wide?.matches) setMenuOpen(false) }
    wide?.addEventListener('change', closeWhenWide)
    const focusFrame = requestAnimationFrame(() => closeButton.current?.focus())
    // Tab stays inside the open drawer instead of leaving the page.
    const keepFocusInside = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { setMenuOpen(false); return }
      if (event.key !== 'Tab') return
      const items = [...(panel.current?.querySelectorAll<HTMLElement>('a[href], button:not(:disabled)') ?? [])]
      if (items.length === 0) return
      const first = items[0], last = items[items.length - 1]
      const inside = panel.current?.contains(document.activeElement)
      if (!inside || (event.shiftKey && document.activeElement === first)) { event.preventDefault(); (event.shiftKey ? last : first).focus() }
      else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus() }
    }
    document.addEventListener('keydown', keepFocusInside)
    return () => {
      cancelAnimationFrame(focusFrame)
      document.removeEventListener('keydown', keepFocusInside)
      wide?.removeEventListener('change', closeWhenWide)
    }
  }, [menuOpen])

  if (!pathname.startsWith('/admin') || pathname === '/admin') {
    return <Navigate to={pathname === '/account' ? '/admin/account' : '/admin/overview'} replace />
  }

  return (
    <div className="workspace-shell page-enter min-h-screen text-slate-900">
      <a className="workspace-skip" href="#main-content" inert={menuOpen}>Skip to main content</a>
      <button
        type="button"
        tabIndex={menuOpen ? 0 : -1}
        aria-hidden={!menuOpen}
        className={`fixed inset-0 z-30 bg-slate-950/50 transition-opacity duration-200 lg:hidden ${menuOpen ? 'opacity-100' : 'pointer-events-none invisible opacity-0'}`}
        aria-label="Close navigation"
        onClick={() => setMenuOpen(false)}
      />

      <aside
        ref={panel}
        id="admin-navigation"
        className={`fixed inset-y-0 left-0 z-40 flex w-64 flex-col overflow-y-auto border-r border-line bg-white duration-200 lg:translate-x-0 ${
          menuOpen ? 'visible translate-x-0 transition-transform' : 'invisible -translate-x-full transition-[transform,visibility] lg:visible'
        }`}
      >
        <div className="flex min-h-16 items-center justify-between gap-2 px-5 py-3">
          <p className="flex min-w-0 items-center gap-2 text-sm font-bold leading-snug text-primary">
            <ShieldCheck size={20} className="shrink-0" aria-hidden="true" />
            <span>CCMS platform administration</span>
          </p>
          <button
            ref={closeButton}
            type="button"
            className="ui-button ui-button-secondary lg:hidden"
            aria-label="Close menu"
            onClick={() => setMenuOpen(false)}
          >
            <X size={20} aria-hidden="true" />
          </button>
        </div>

        <nav aria-label="Administration sections" className="flex-1 px-3 py-2">
          <div className="grid gap-1">
            {adminNavigation.map(({ to, label, icon: Icon }) => (
              <NavLink
                key={to}
                to={to}
                onClick={() => setMenuOpen(false)}
                className={({ isActive }) =>
                  `flex min-h-11 items-center gap-3 rounded-[var(--radius-control)] px-3 text-sm transition-colors duration-150 ${
                    isActive ? 'bg-tint font-bold text-primary' : 'font-semibold text-[#3d5265] hover:bg-surface'
                  }`
                }
              >
                <Icon size={19} aria-hidden="true" />
                {label}
              </NavLink>
            ))}
          </div>
        </nav>

        <div className="grid gap-3 border-t border-line p-4">
          <div className="min-w-0">
            <strong className="block truncate text-sm text-ink">{user?.fullName}</strong>
            <span className="text-xs text-muted">Platform administrator</span>
          </div>
          <button
            type="button"
            className="ui-button ui-button-secondary w-full"
            disabled={state === 'pending'}
            onClick={() => { setMenuOpen(false); void signOutEverywhere() }}
          >
            <LogOut size={17} aria-hidden="true" />
            {state === 'pending' ? 'Signing out…' : 'Sign out'}
          </button>
        </div>
      </aside>

      {/* While the phone drawer is open, nothing behind it can be reached. */}
      <div className="min-h-screen lg:pl-64" inert={menuOpen}>
        <header className="sticky top-0 z-20 flex min-h-16 items-center justify-between gap-2 border-b border-line bg-white px-3 sm:px-7">
          <div className="flex min-w-0 items-center gap-3">
            <button
              ref={menuButton}
              type="button"
              className="ui-button ui-button-secondary lg:hidden"
              aria-label="Open navigation"
              aria-expanded={menuOpen}
              aria-controls="admin-navigation"
              onClick={() => setMenuOpen(true)}
            >
              <MenuIcon size={20} aria-hidden="true" />
            </button>
            <p className="truncate text-sm font-semibold text-primary lg:hidden">Platform administration</p>
          </div>
          <Menu
            label="Account menu"
            trigger={<><Settings size={17} aria-hidden="true" /><ChevronDown size={16} aria-hidden="true" /></>}
            heading={<><strong className="block text-sm text-ink">{user?.fullName}</strong><span className="text-xs text-muted">Platform administrator</span></>}
            actions={[
              { label: 'Account', icon: <Settings size={17} aria-hidden="true" />, onSelect: () => void navigate('/admin/account') },
              { label: state === 'pending' ? 'Signing out…' : 'Sign out', icon: <LogOut size={17} aria-hidden="true" />, onSelect: () => void signOutEverywhere() },
            ]}
          />
        </header>
        <main id="main-content" tabIndex={-1} className="px-4 py-6 sm:px-7">
          {state === 'failed' && <p role="alert" className="workspace-error mb-4">Unable to revoke your sessions. Try signing out again.</p>}
          {pathname === '/admin/overview' && <FirstUseChecklist />}
          <ErrorBoundary key={pathname} fallback={(reference) => <ErrorPage kind="general-error" reference={reference} />}>
            <div key={pathname} className="page-enter">
              <Routes>
                <Route path="/admin/overview" element={<AdminOverviewPage />} />
                <Route path="/admin/accounts" element={<AdminAccountsPage />} />
                <Route path="/admin/accounts/:id" element={<AdminAccountPage />} />
                <Route path="/admin/organizations" element={<AdminOrganizationsPage />} />
                <Route path="/admin/organizations/:id" element={<AdminOrganizationPage />} />
                <Route path="/admin/admins" element={<PlatformAdminsPage />} />
                <Route path="/admin/audit" element={<AdminAuditPage />} />
                <Route path="/admin/health" element={<AdminHealthPage />} />
                <Route path="/admin/account" element={<AccountPage />} />
                <Route path="*" element={<ErrorPage kind="not-found" />} />
              </Routes>
            </div>
          </ErrorBoundary>
        </main>
        <footer className="px-4 pb-6 sm:px-7"><LegalLinks /></footer>
      </div>
    </div>
  )
}
