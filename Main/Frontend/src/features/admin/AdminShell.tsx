import { ChevronDown, LogOut, Settings, ShieldCheck } from 'lucide-react'
import { Navigate, Route, Routes, useLocation, useNavigate } from 'react-router'
import { ErrorBoundary, Menu, TabLinks } from '../../components/ui'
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
import PlatformAdminsPage from '../../pages/admin/PlatformAdminsPage'

const tabs = [
  { to: '/admin/accounts', label: 'Accounts' },
  { to: '/admin/organizations', label: 'Organizations' },
  { to: '/admin/admins', label: 'Administrators' },
  { to: '/admin/audit', label: 'Audit' },
  { to: '/admin/health', label: 'Health' },
  { to: '/admin/account', label: 'My account' },
]

/** The whole app for a platform administration account. It never loads organization or complaint data. */
export default function AdminShell() {
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const { user } = useAuth()
  const { state, signOutEverywhere } = useConfirmedSignOut()
  const current = tabs.find((tab) => pathname === tab.to || pathname.startsWith(`${tab.to}/`))?.to ?? ''

  if (!pathname.startsWith('/admin') || pathname === '/admin') {
    return <Navigate to={pathname === '/account' ? '/admin/account' : '/admin/accounts'} replace />
  }

  return (
    <div className="workspace-shell page-enter min-h-screen text-slate-900">
      <a className="workspace-skip" href="#main-content">Skip to main content</a>
      <header className="sticky top-0 z-20 flex min-h-16 items-center justify-between gap-2 border-b border-line bg-white px-3 sm:px-7">
        <p className="flex min-w-0 items-center gap-2 text-sm font-semibold text-primary">
          <ShieldCheck size={20} aria-hidden="true" />
          <span className="truncate">CCMS platform administration</span>
        </p>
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
        <div className="workspace mb-5"><TabLinks tabs={tabs} current={current} label="Administration sections" /></div>
        {state === 'failed' && <p role="alert" className="workspace-error mb-4">Unable to revoke your sessions. Try signing out again.</p>}
        {pathname === '/admin/accounts' && <FirstUseChecklist />}
        <ErrorBoundary key={pathname} fallback={(reference) => <ErrorPage kind="general-error" reference={reference} />}>
          <div key={pathname} className="page-enter">
            <Routes>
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
  )
}
