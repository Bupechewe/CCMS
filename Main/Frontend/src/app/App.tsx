import axios from 'axios'
import { lazy, Suspense, useEffect, useRef, useState, type ReactNode } from 'react'
import {
  BarChart3,
  Bell,
  ClipboardList,
  ClipboardPlus,
  LayoutDashboard,
  LogOut,
  Menu,
  Settings,
  X,
} from 'lucide-react'
import {
  BrowserRouter,
  NavLink,
  Route,
  Routes,
  useLocation,
  useNavigate,
} from 'react-router'
import { AuthProvider } from '../stores/auth/AuthContext'
import { QueryProvider } from './QueryProvider'
import { ConfirmProvider, useConfirm } from '../components/ui'
import ProtectedRoute from '../features/auth/ProtectedRoute'
import { useAuth } from '../stores/auth/useAuth'
import { OrganizationProvider } from '../stores/organizations/OrganizationProvider'
import { revokeSessions } from '../api/auth'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { canAdminister, getWorkspaceRole, workspaceRoleLabel } from '../stores/organizations/workspaceRoles'
import { ComplaintPortalEntryPage, CreateOrganizationEntryPage, PublicLandingPage } from '../pages/PublicEntryPages'
import '../styles/App.css'

const LoginPage = lazy(() => import('../pages/LoginPage'))
const RegistrationPage = lazy(() => import('../pages/RegistrationPage'))
const VerifyEmailPage = lazy(() => import('../pages/VerifyEmailPage'))
const ForgotPasswordPage = lazy(() => import('../pages/ForgotPasswordPage'))
const ResetPasswordPage = lazy(() => import('../pages/ResetPasswordPage'))
const AccountPage = lazy(() => import('../pages/AccountPage'))
const TrackComplaintPage = lazy(() => import('../pages/TrackComplaintPage'))
const DashboardPage = lazy(() => import('../pages/DashboardPage'))
const ComplaintsPage = lazy(() => import('../pages/ComplaintsPage'))
const MyComplaintsPage = lazy(() => import('../pages/MyComplaintsPage'))
const ComplaintDetailPage = lazy(() => import('../pages/ComplaintDetailPage'))
const NotificationsPage = lazy(() => import('../pages/NotificationsPage'))
const OrganizationSettingsPage = lazy(() => import('../pages/OrganizationSettingsPage'))
const OrganizationProfilePage = lazy(() => import('../pages/OrganizationProfilePage'))
const OrganizationPrioritiesPage = lazy(() => import('../pages/OrganizationPrioritiesPage'))
const PublicComplaintPortalPage = lazy(() => import('../pages/PublicComplaintPortalPage'))
const PublicComplaintConfirmationPage = lazy(() => import('../pages/PublicComplaintConfirmationPage'))
const PublicComplaintTrackingPage = lazy(() => import('../pages/PublicComplaintTrackingPage'))
const AcceptInvitationPage = lazy(() => import('../pages/AcceptInvitationPage'))
const ErrorPage = lazy(() => import('../pages/ErrorPage'))
const OrganizationConfigurationPage = lazy(() => import('../pages/OrganizationConfigurationPage'))
const CreateOrganizationPage = lazy(() => import('../pages/CreateOrganizationPage'))
const OrganizationSetupPage = lazy(() => import('../pages/OrganizationSetupPage'))
const WorkflowConfigurationPage = lazy(() => import('../pages/WorkflowConfigurationPage'))
const ReportsPage = lazy(() => import('../pages/ReportsPage'))

function AppShell() {
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false)
  const menuButton = useRef<HTMLButtonElement>(null)
  const closeMenuButton = useRef<HTMLButtonElement>(null)
  const menuWasOpen = useRef(false)

  // The phone menu takes focus when it opens, closes on Escape and hands focus back.
  useEffect(() => {
    if (!mobileMenuOpen) {
      if (menuWasOpen.current) menuButton.current?.focus()
      menuWasOpen.current = false
      return
    }
    menuWasOpen.current = true
    closeMenuButton.current?.focus()
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setMobileMenuOpen(false)
    }
    document.addEventListener('keydown', closeOnEscape)
    return () => document.removeEventListener('keydown', closeOnEscape)
  }, [mobileMenuOpen])

  const [switchError, setSwitchError] = useState(false)
  const [signOutState, setSignOutState] = useState<'idle' | 'pending' | 'failed'>('idle')
  const {
    activeOrganization,
    organizations,
    isLoading,
    hasError,
    retry,
    isSwitching,
    selectOrganization,
  } = useActiveOrganization()
  const { signOut } = useAuth()
  const confirm = useConfirm()
  const navigate = useNavigate()
  const { pathname, search } = useLocation()
  const requestedOrganization = pathname === '/dashboard' || pathname === '/settings/setup'
    ? new URLSearchParams(search).get('organization') : null
  const requestedWorkspaceUnavailable = requestedOrganization !== null && Number(requestedOrganization) !== activeOrganization?.id
  const personalRoute = pathname === '/account' || pathname === '/my-complaints' || pathname === '/organizations/new'

  const role = getWorkspaceRole(activeOrganization?.role)
  const permits = (permission: string, legacy: boolean) =>
    activeOrganization?.permissions?.includes(permission) ?? legacy
  const administer = permits('ManageOrganization', canAdminister(role))
  const canViewReports = permits('ViewReports', canAdminister(role))
  const canViewQueue = permits('ViewOrganizationComplaints', canAdminister(role) || role === 'member') ||
    permits('ViewAssignedComplaints', role === 'handler')
  const navigation = [
    { label: role === 'handler' ? 'My dashboard' : 'Dashboard', path: '/dashboard', icon: LayoutDashboard },
    ...(canViewQueue ? [{ label: role === 'handler' ? 'Assigned complaints' : 'Complaints', path: '/complaints', icon: ClipboardList }] : []),
    ...(role === 'handler' ? [{ label: 'Work history', path: '/work-history', icon: ClipboardList }] : []),
    { label: 'My complaints', path: '/my-complaints', icon: ClipboardList },
    ...(activeOrganization?.allowRegisteredSubmissions && role !== 'none' ? [
      { label: 'Submit complaint', path: `/public/organizations/${encodeURIComponent(activeOrganization.slug)}`, icon: ClipboardPlus },
    ] : []),
    ...(role !== 'none' ? [{ label: 'Notifications', path: '/notifications', icon: Bell }] : []),
    ...(canViewReports ? [
      { label: 'Analytics', path: '/analytics', icon: BarChart3 },
      { label: 'Reports', path: '/reports', icon: BarChart3 },
    ] : []),
    ...(administer ? [{ label: 'Settings', path: '/settings', icon: Settings }] : []),
    { label: 'Account', path: '/account', icon: Settings },
    { label: 'Track complaint', path: '/track', icon: ClipboardList },
  ]

  async function switchOrganization(id: number) {
    if (id === activeOrganization?.id) return
    setSwitchError(false)
    const selection = selectOrganization(id)
    setMobileMenuOpen(false)
    void navigate('/dashboard')
    if (!await selection) setSwitchError(true)
  }

  function organizationRoute(allowed: boolean, page: ReactNode) {
    if (isLoading) return <p role="status">Loading organization permissions…</p>
    return allowed ? page : <ErrorPage kind="access-denied" />
  }

  async function handleSignOut() {
    const confirmed = await confirm({
      title: 'Sign out?',
      message: 'Signing out ends your session on all of your devices, not only this one.',
      confirmLabel: 'Sign out',
    })
    if (!confirmed) return
    setSignOutState('pending')
    try {
      await revokeSessions()
    } catch (error) {
      if (!axios.isAxiosError(error) || error.response?.status !== 401) {
        setSignOutState('failed')
        return
      }
    }
    signOut()
    void navigate('/login', { replace: true })
  }

  return (
    <div className="workspace-shell min-h-screen text-slate-900">
      <a className="workspace-skip" href="#main-content">Skip to main content</a>
      {mobileMenuOpen && (
        <button
          type="button"
          className="fixed inset-0 z-30 bg-slate-950/50 lg:hidden"
          aria-label="Close navigation"
          onClick={() => setMobileMenuOpen(false)}
        />
      )}

      <aside
        id="primary-navigation"
        className={`fixed inset-y-0 left-0 z-40 flex w-64 flex-col border-r border-slate-200 bg-white transition-transform lg:translate-x-0 ${
          mobileMenuOpen ? 'visible translate-x-0' : 'invisible -translate-x-full lg:visible'
        }`}
      >
        <div className="flex h-20 items-center justify-between border-b border-slate-100 px-6">
          <div className="flex items-center gap-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-[var(--ccms-navy)] text-white">
              <ClipboardList size={22} aria-hidden="true" />
            </div>
            <div>
              <div className="text-base font-bold tracking-tight">CCMS</div>
              <div className="text-xs text-slate-500">
                Complaint Management
              </div>
            </div>
          </div>

          <button
            ref={closeMenuButton}
            type="button"
            className="rounded-lg p-2 text-slate-500 hover:bg-slate-100 lg:hidden"
            aria-label="Close menu"
            onClick={() => setMobileMenuOpen(false)}
          >
            <X size={20} />
          </button>
        </div>

        <div className="border-b border-slate-100 px-4 py-4 md:hidden">
          <label
            htmlFor="mobile-active-organization"
            className="mb-2 block text-xs font-semibold uppercase tracking-wide text-slate-500"
          >
            Active organization
          </label>

          {activeOrganization ? (
            <>
              <select
                id="mobile-active-organization"
                value={activeOrganization.id}
                onChange={(event) => void switchOrganization(Number(event.target.value))}
                disabled={organizations.length <= 1 || isSwitching}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-800 focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-70"
              >
                {organizations.map((organization) => (
                  <option key={organization.id} value={organization.id}>
                    {organization.name}
                  </option>
                ))}
              </select>

              <p className="mt-2 text-xs text-slate-500">
                {workspaceRoleLabel[role]}
              </p>
            </>
          ) : (
            <p className="text-sm text-slate-500">
              No active organization
            </p>
          )}
        </div>

        <nav aria-label="Main navigation" className="flex-1 space-y-1 px-3 py-6">
          {navigation.map(({ label, path, icon: Icon }) => (
            <NavLink
              key={path}
              to={path}
              onClick={() => setMobileMenuOpen(false)}
              className={({ isActive }) =>
                `flex items-center gap-3 rounded-xl px-4 py-3 text-sm font-medium transition-colors ${
                  isActive
                    ? 'bg-[var(--ccms-blue-tint)] text-[var(--ccms-navy)]'
                    : 'text-slate-600 hover:bg-slate-100 hover:text-slate-900'
                }`
              }
            >
              <Icon size={19} aria-hidden="true" />
              {label}
            </NavLink>
          ))}
        </nav>

      </aside>

      <div className="min-h-screen lg:pl-64">
        <header className="sticky top-0 z-20 flex h-20 items-center justify-between border-b border-slate-200 bg-white/95 px-5 backdrop-blur sm:px-8">
          <div className="flex items-center gap-3">
            <button
              ref={menuButton}
              type="button"
              className="rounded-lg p-2 text-slate-700 hover:bg-slate-100 lg:hidden"
              aria-label="Open navigation"
              aria-expanded={mobileMenuOpen}
              aria-controls="primary-navigation"
              onClick={() => setMobileMenuOpen(true)}
            >
              <Menu size={22} />
            </button>

            <div>
              <p className="text-sm font-semibold text-slate-900">
                Complaint Management System
              </p>
              <p className="text-xs text-slate-500">
                {workspaceRoleLabel[role]}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-3">
            {activeOrganization && (
              <div className="hidden min-w-0 items-center gap-2 md:flex">
                <label htmlFor="active-organization" className="sr-only">
                  Active organization
                </label>
                <select
                  id="active-organization"
                  value={activeOrganization.id}
                  onChange={(event) => void switchOrganization(Number(event.target.value))}
                  disabled={organizations.length <= 1 || isSwitching}
                  className="max-w-48 rounded-lg border border-slate-200 bg-white px-3 py-2 text-sm font-medium text-slate-800 focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-70"
                >
                  {organizations.map((organization) => (
                    <option key={organization.id} value={organization.id}>
                      {organization.name}
                    </option>
                  ))}
                </select>
              </div>
            )}
            <button
              type="button"
              onClick={() => void handleSignOut()}
              disabled={signOutState === 'pending'}
              className="inline-flex items-center gap-2 rounded-xl border border-slate-200 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
            >
              <LogOut size={17} aria-hidden="true" />
              <span className="hidden sm:inline">Sign out</span>
              <span className="sr-only sm:hidden">Sign out</span>
            </button>
          </div>
        </header>

        <main id="main-content" tabIndex={-1} className="px-5 py-8 sm:px-8 lg:py-10">
          <Suspense fallback={<div role="status" className="py-12 text-center text-sm text-slate-500">Loading page...</div>}>
            {switchError && <p role="alert" className="workspace-error mb-4">Unable to switch organizations. Check that you still have access and try again.</p>}
            {signOutState === 'failed' && <p role="alert" className="workspace-error mb-4">Unable to revoke your sessions. Try signing out again.</p>}
            {isSwitching ? <p role="status">Switching organization…</p>
              : isLoading ? <p role="status">Loading account and organizations…</p>
                : hasError && !activeOrganization ? <section>
                  <p role="alert">Unable to load your account and organizations.</p>
                  <button type="button" className="workspace-secondary" onClick={() => void retry?.()}>Try again</button>
                </section>
                  : requestedWorkspaceUnavailable ? <ErrorPage kind="access-denied"
                    message="Your account has no active membership for the requested organization." />
                    : !activeOrganization && organizations.length > 1 && !personalRoute ? <section className="workspace">
                    <h1 className="text-2xl font-bold">Choose an organization</h1>
                    <ul className="grid gap-3">
                      {organizations.map((organization) => <li key={organization.id}>
                        <button type="button" className="workspace-secondary" onClick={() => void switchOrganization(organization.id)}>
                          {organization.name}
                        </button>
                        <p className="workspace-meta">{workspaceRoleLabel[getWorkspaceRole(organization.role)]}</p>
                      </li>)}
                    </ul>
                  </section> : (
              <Routes key={`${activeOrganization?.id ?? 'personal'}:${role}`}>
                <Route path="/dashboard" element={<DashboardPage />} />
                <Route path="/organizations/new" element={<CreateOrganizationPage />} />
                <Route path="/my-complaints" element={<MyComplaintsPage />} />
                <Route path="/account" element={<AccountPage />} />
                <Route path="/complaints" element={organizationRoute(canViewQueue, <ComplaintsPage />)} />
                <Route path="/complaints/:complaintId" element={organizationRoute(canViewQueue, <ComplaintDetailPage />)} />
                <Route path="/work-history" element={organizationRoute(role === 'handler', <ComplaintsPage historyOnly />)} />
                <Route path="/analytics" element={organizationRoute(canViewReports, <ReportsPage mode="analytics" />)} />
                <Route path="/notifications" element={organizationRoute(role !== 'none', <NotificationsPage />)} />
                <Route path="/reports" element={organizationRoute(canViewReports, <ReportsPage />)} />
                <Route path="/settings" element={organizationRoute(administer, <OrganizationSettingsPage />)} />
                <Route path="/settings/profile" element={organizationRoute(administer, <OrganizationProfilePage />)} />
                <Route path="/settings/priorities" element={organizationRoute(administer, <OrganizationPrioritiesPage />)} />
                <Route path="/settings/setup" element={organizationRoute(administer, <OrganizationSetupPage />)} />
                <Route path="/settings/configuration" element={organizationRoute(administer, <OrganizationConfigurationPage />)} />
                <Route path="/settings/workflows" element={organizationRoute(administer, <WorkflowConfigurationPage />)} />
                <Route path="/access-denied" element={<ErrorPage kind="access-denied" />} />
                <Route path="/not-found" element={<ErrorPage kind="not-found" />} />
                <Route path="*" element={<ErrorPage kind="not-found" />} />
              </Routes>
            )}
          </Suspense>
        </main>
      </div>
    </div>
  )
}

function App() {
  return (
    <QueryProvider>
      <ConfirmProvider>
      <AuthProvider>
        <BrowserRouter>
          <Routes>
            <Route path="/" element={<PublicLandingPage />} />
            <Route path="/create-organization" element={<CreateOrganizationEntryPage />} />
            <Route path="/submit-complaint" element={<ComplaintPortalEntryPage />} />
            <Route path="/login" element={<LoginPage />} />
            <Route path="/track" element={<Suspense fallback={<p role="status">Loading…</p>}><TrackComplaintPage /></Suspense>} />
            <Route path="/register" element={<RegistrationPage />} />
            <Route path="/verify-email" element={<VerifyEmailPage />} />
            <Route path="/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/resend-verification" element={<ForgotPasswordPage key="verification" verification />} />
            <Route path="/reset-password" element={<ResetPasswordPage />} />
            <Route path="/accept-invitation" element={<AcceptInvitationPage />} />
            <Route path="/public/organizations/:slug" element={<PublicComplaintPortalPage />} />
            <Route path="/public/complaints/:reference/confirmation" element={<PublicComplaintConfirmationPage />} />
            <Route path="/public/complaints/:reference/track" element={<PublicComplaintTrackingPage />} />
            <Route
              path="/*"
              element={
                <ProtectedRoute>
                  <OrganizationProvider>
                    <AppShell />
                  </OrganizationProvider>
                </ProtectedRoute>
              }
            />
          </Routes>
        </BrowserRouter>
      </AuthProvider>
      </ConfirmProvider>
    </QueryProvider>
  )
}

export default App
