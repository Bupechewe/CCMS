import { lazy, Suspense, useEffect, useRef, useState, type ReactNode } from 'react'
import {
  BarChart3,
  ClipboardList,
  ClipboardPlus,
  LayoutDashboard,
  ChevronDown,
  LogOut,
  Menu as MenuIcon,
  Settings,
  UserRound,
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
import { useQuery } from '@tanstack/react-query'
import { AuthProvider } from '../stores/auth/AuthContext'
import { QueryProvider } from './QueryProvider'
import { ConfirmProvider, ErrorBoundary, Menu, Message, Skeleton, TabLinks, ToastProvider } from '../components/ui'
import NotificationBell from '../components/NotificationBell'
import { LiveUpdatesProvider } from '../features/live/LiveUpdatesProvider'
import { useLiveQueue } from '../features/live/live-context'
import ProtectedRoute from '../features/auth/ProtectedRoute'
import { useAuth } from '../stores/auth/useAuth'
import { OrganizationProvider } from '../stores/organizations/OrganizationProvider'
import { getAccountContext } from '../api/auth'
import { useConfirmedSignOut } from '../features/auth/useConfirmedSignOut'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { canAdminister, getWorkspaceRole, workspaceRoleLabel } from '../stores/organizations/workspaceRoles'
import { acceptsOrganizationParameter } from '../stores/organizations/organization-parameter'
import { LegalLinks } from '../components/LegalLinks'
import { FirstUseChecklist } from '../components/FirstUseChecklist'
import { ComplaintPortalEntryPage, CreateOrganizationEntryPage, PublicLandingPage } from '../pages/PublicEntryPages'
import '../styles/App.css'

const RecoverAccountPage = lazy(() => import('../pages/RecoverAccountPage'))
const ForcedPasswordPage = lazy(() => import('../pages/ForcedPasswordPage'))
const AdminShell = lazy(() => import('../features/admin/AdminShell'))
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
const LegalPage = lazy(() => import('../pages/LegalPage'))
const OrganizationLegalPage = lazy(() => import('../pages/OrganizationLegalPage'))
const TermsGate = lazy(() => import('../features/legal/TermsGate'))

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
    // A wider window shows the navigation permanently, and the page behind must not stay unusable.
    const wide = window.matchMedia?.('(min-width: 64rem)')
    const closeWhenWide = () => { if (wide?.matches) setMobileMenuOpen(false) }
    wide?.addEventListener('change', closeWhenWide)
    const focusFrame = requestAnimationFrame(() => closeMenuButton.current?.focus())
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setMobileMenuOpen(false)
    }
    document.addEventListener('keydown', closeOnEscape)
    return () => {
      cancelAnimationFrame(focusFrame)
      document.removeEventListener('keydown', closeOnEscape)
      wide?.removeEventListener('change', closeWhenWide)
    }
  }, [mobileMenuOpen])

  const [switchError, setSwitchError] = useState(false)
  const { state: signOutState, signOutEverywhere } = useConfirmedSignOut()
  // Suspended organizations are left out of the workspace list, so they are named here.
  const account = useQuery({ queryKey: ['account'], queryFn: getAccountContext, staleTime: 60_000 })
  const suspended = account.data?.suspendedOrganizations ?? []
  const {
    activeOrganization,
    organizations,
    isLoading,
    hasError,
    retry,
    isSwitching,
    selectOrganization,
  } = useActiveOrganization()
  const { user } = useAuth()
  const navigate = useNavigate()
  const { pathname, search } = useLocation()
  const requestedOrganization = acceptsOrganizationParameter(pathname)
    ? new URLSearchParams(search).get('organization') : null
  const requestedWorkspaceUnavailable = requestedOrganization !== null && Number(requestedOrganization) !== activeOrganization?.id
  const personalRoute = pathname === '/account' || pathname === '/my-complaints' || pathname === '/organizations/new' ||
    pathname === '/notifications'

  const role = getWorkspaceRole(activeOrganization?.role)
  const permits = (permission: string, legacy: boolean) =>
    activeOrganization?.permissions?.includes(permission) ?? legacy
  const administer = permits('ManageOrganization', canAdminister(role))
  const canViewReports = permits('ViewReports', canAdminister(role))
  const canViewQueue = permits('ViewOrganizationComplaints', canAdminister(role) || role === 'member') ||
    permits('ViewAssignedComplaints', role === 'handler')
  const navigation: Array<{ group: string; items: Array<{ label: string; path: string; icon: typeof Settings }> }> = [
    {
      group: 'Work',
      items: [
        { label: role === 'handler' ? 'My dashboard' : 'Dashboard', path: '/dashboard', icon: LayoutDashboard },
        ...(canViewQueue ? [{ label: role === 'handler' ? 'Assigned complaints' : 'Complaints', path: '/complaints', icon: ClipboardList }] : []),
        ...(role === 'handler' ? [{ label: 'Work history', path: '/work-history', icon: ClipboardList }] : []),
      ],
    },
    {
      group: 'My complaints',
      items: [
        { label: 'My complaints', path: '/my-complaints', icon: ClipboardList },
        ...(activeOrganization?.allowRegisteredSubmissions && role !== 'none' ? [
          { label: 'Submit complaint', path: `/public/organizations/${encodeURIComponent(activeOrganization.slug)}`, icon: ClipboardPlus },
        ] : []),
        { label: 'Track complaint', path: '/track', icon: ClipboardList },
      ],
    },
    ...(canViewReports ? [{
      group: 'Insights',
      items: [
        { label: 'Analytics', path: '/analytics', icon: BarChart3 },
        { label: 'Reports', path: '/reports', icon: BarChart3 },
      ],
    }] : []),
    ...(administer ? [{ group: 'Settings', items: [{ label: 'Settings', path: '/settings', icon: Settings }] }] : []),
  ]
  const settingsTabs = [
    { to: '/settings/setup', label: 'Setup' },
    { to: '/settings/profile', label: 'Profile' },
    { to: '/settings', label: 'Members', end: true },
    { to: '/settings/priorities', label: 'Priorities' },
    { to: '/settings/configuration', label: 'Configuration' },
    { to: '/settings/workflows', label: 'Workflows' },
    { to: '/settings/legal', label: 'Legal text' },
  ]
  const onSettingsPage = administer && settingsTabs.some((tab) => tab.to === pathname)
  useLiveQueue(permits('ViewOrganizationComplaints', canAdminister(role) || role === 'member') ? activeOrganization?.id : undefined)
  const initials = (user?.fullName ?? '?').split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]!.toUpperCase()).join('')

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

  return (
    <div className="workspace-shell min-h-screen text-slate-900">
      <a className="workspace-skip" href="#main-content" inert={mobileMenuOpen}>Skip to main content</a>
      <button
        type="button"
        tabIndex={mobileMenuOpen ? 0 : -1}
        aria-hidden={!mobileMenuOpen}
        className={`fixed inset-0 z-30 bg-slate-950/50 transition-opacity duration-200 lg:hidden ${mobileMenuOpen ? 'opacity-100' : 'pointer-events-none invisible opacity-0'}`}
        aria-label="Close navigation"
        onClick={() => setMobileMenuOpen(false)}
      />

      <aside
        id="primary-navigation"
        className={`fixed inset-y-0 left-0 z-40 flex w-64 flex-col overflow-y-auto border-r border-line bg-white duration-200 lg:translate-x-0 ${
          mobileMenuOpen ? 'visible translate-x-0 transition-transform' : 'invisible -translate-x-full transition-[transform,visibility] lg:visible'
        }`}
      >
        <div className="flex h-16 items-center justify-between px-5">
          <strong className="text-lg text-primary">CCMS</strong>
          <button
            ref={closeMenuButton}
            type="button"
            className="ui-button ui-button-secondary lg:hidden"
            aria-label="Close menu"
            onClick={() => setMobileMenuOpen(false)}
          >
            <X size={20} aria-hidden="true" />
          </button>
        </div>

        <div className="border-b border-line px-4 pb-4 md:hidden">
          <label
            htmlFor="mobile-active-organization"
            className="mb-2 block text-xs font-semibold uppercase tracking-wide text-muted"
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
                className="form-input"
              >
                {organizations.map((organization) => (
                  <option key={organization.id} value={organization.id}>
                    {organization.name}
                  </option>
                ))}
              </select>
              <p className="mt-2 text-xs text-muted">{workspaceRoleLabel[role]}</p>
            </>
          ) : (
            <p className="text-sm text-muted">No active organization</p>
          )}
        </div>

        <nav aria-label="Main navigation" className="flex-1 px-3 py-3">
          {navigation.map((group) => (
            <div key={group.group}>
              <p className="px-3 pb-1 pt-3 text-[0.6875rem] font-bold uppercase tracking-wider text-muted">{group.group}</p>
              <div className="grid gap-1">
                {group.items.map(({ label, path, icon: Icon }) => (
                  <NavLink
                    key={path}
                    to={path}
                    onClick={() => setMobileMenuOpen(false)}
                    className={({ isActive }) =>
                      `flex min-h-11 items-center gap-3 rounded-[var(--radius-control)] px-3 text-sm font-semibold transition-colors duration-150 ${
                        isActive ? 'bg-tint text-primary' : 'text-[#3d5265] hover:bg-surface'
                      }`
                    }
                  >
                    <Icon size={19} aria-hidden="true" />
                    {label}
                  </NavLink>
                ))}
              </div>
            </div>
          ))}
        </nav>
      </aside>

      {/* While the phone menu is open, nothing behind it can be reached. */}
      <div className="min-h-screen lg:pl-64" inert={mobileMenuOpen}>
        <header className="sticky top-0 z-20 flex min-h-16 items-center justify-between gap-2 border-b border-line bg-white px-3 sm:px-7">
          <div className="flex min-w-0 items-center gap-3">
            <button
              ref={menuButton}
              type="button"
              className="ui-button ui-button-secondary lg:hidden"
              aria-label="Open navigation"
              aria-expanded={mobileMenuOpen}
              aria-controls="primary-navigation"
              onClick={() => setMobileMenuOpen(true)}
            >
              <MenuIcon size={20} aria-hidden="true" />
            </button>
            <div className="min-w-0">
              <p className="truncate text-sm font-semibold text-primary">{activeOrganization?.name ?? 'Complaint Management System'}</p>
              <p className="text-xs text-muted">{workspaceRoleLabel[role]}</p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            {activeOrganization && organizations.length > 1 && (
              <div className="hidden min-w-0 items-center gap-2 md:flex">
                <label htmlFor="active-organization" className="sr-only">Active organization</label>
                <select
                  id="active-organization"
                  value={activeOrganization.id}
                  onChange={(event) => void switchOrganization(Number(event.target.value))}
                  disabled={isSwitching}
                  className="form-input max-w-52"
                >
                  {organizations.map((organization) => (
                    <option key={organization.id} value={organization.id}>{organization.name}</option>
                  ))}
                </select>
              </div>
            )}
            <NotificationBell />
            <Menu
              // The name begins with the initials shown on the button, so voice control can say what is seen.
              label={initials ? `${initials}, account menu` : 'Account menu'}
              trigger={<><span className="flex h-7 w-7 items-center justify-center rounded-full bg-tint text-xs font-bold text-primary" aria-hidden="true">{initials || <UserRound size={14} />}</span><ChevronDown size={16} aria-hidden="true" /></>}
              heading={<><strong className="block text-sm text-ink">{user?.fullName}</strong><span className="text-xs text-muted">{workspaceRoleLabel[role]}</span></>}
              actions={[
                { label: 'Account', icon: <Settings size={17} aria-hidden="true" />, onSelect: () => void navigate('/account') },
                { label: signOutState === 'pending' ? 'Signing out…' : 'Sign out', icon: <LogOut size={17} aria-hidden="true" />, onSelect: () => void signOutEverywhere() },
              ]}
            />
          </div>
        </header>

        {/* Tall enough to keep the footer off the first screen, so it does not jump while a page loads. */}
        <main id="main-content" tabIndex={-1} className="min-h-[calc(100vh-4rem)] px-4 py-6 sm:px-7 lg:py-8">
          <ErrorBoundary key={pathname} fallback={(reference) => <ErrorPage kind="general-error" reference={reference} />}>
          {onSettingsPage && <div className="workspace mb-5"><TabLinks tabs={settingsTabs} current={pathname} label="Settings sections" /></div>}
          <Suspense fallback={<div className="py-6"><Skeleton label="Loading page..." rows={5} /></div>}>
            <div key={pathname} className="page-enter">
            {suspended.length > 0 && (
              <Message tone="warning" className="mb-4">
                {suspended.map((organization) => organization.name).join(', ')} {suspended.length === 1 ? 'is' : 'are'} suspended
                by the platform and unavailable until restored.
              </Message>
            )}
            {switchError && <p role="alert" className="workspace-error mb-4">Unable to switch organizations. Check that you still have access and try again.</p>}
            {signOutState === 'failed' && <p role="alert" className="workspace-error mb-4">Unable to revoke your sessions. Try signing out again.</p>}
            {isSwitching ? <p role="status">Switching organization…</p>
              : isLoading ? <Skeleton label="Loading account and organizations…" rows={3} />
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
              <>
              {pathname === '/dashboard' && <FirstUseChecklist />}
              <Routes key={`${activeOrganization?.id ?? 'personal'}:${role}`}>
                <Route path="/dashboard" element={<DashboardPage />} />
                <Route path="/organizations/new" element={<CreateOrganizationPage />} />
                <Route path="/my-complaints" element={<MyComplaintsPage />} />
                <Route path="/account" element={<AccountPage />} />
                <Route path="/complaints" element={organizationRoute(canViewQueue, <ComplaintsPage />)} />
                <Route path="/complaints/:complaintId" element={organizationRoute(canViewQueue, <ComplaintDetailPage />)} />
                <Route path="/work-history" element={organizationRoute(role === 'handler', <ComplaintsPage historyOnly />)} />
                <Route path="/analytics" element={organizationRoute(canViewReports, <ReportsPage mode="analytics" />)} />
                <Route path="/notifications" element={<NotificationsPage />} />
                <Route path="/reports" element={organizationRoute(canViewReports, <ReportsPage />)} />
                <Route path="/settings" element={organizationRoute(administer, <OrganizationSettingsPage />)} />
                <Route path="/settings/profile" element={organizationRoute(administer, <OrganizationProfilePage />)} />
                <Route path="/settings/priorities" element={organizationRoute(administer, <OrganizationPrioritiesPage />)} />
                <Route path="/settings/setup" element={organizationRoute(administer, <OrganizationSetupPage />)} />
                <Route path="/settings/configuration" element={organizationRoute(administer, <OrganizationConfigurationPage />)} />
                <Route path="/settings/workflows" element={organizationRoute(administer, <WorkflowConfigurationPage />)} />
                <Route path="/settings/legal" element={organizationRoute(administer, <OrganizationLegalPage />)} />
                <Route path="/admin/*" element={<ErrorPage kind="access-denied" />} />
                <Route path="/access-denied" element={<ErrorPage kind="access-denied" />} />
                <Route path="/not-found" element={<ErrorPage kind="not-found" />} />
                <Route path="*" element={<ErrorPage kind="not-found" />} />
              </Routes>
              </>
            )}
            </div>
          </Suspense>
          </ErrorBoundary>
        </main>
        <footer className="px-4 pb-6 sm:px-7">
          <LegalLinks slug={activeOrganization?.slug} />
        </footer>
      </div>
    </div>
  )
}

/** Chooses what a signed-in account sees. */
function SignedInArea() {
  const { user } = useAuth()
  if (user?.mustChangePassword) return <Suspense fallback={null}><ForcedPasswordPage /></Suspense>
  if (user?.termsAcceptanceRequired) return <Suspense fallback={null}><TermsGate /></Suspense>
  if (user?.isPlatformAdmin) {
    return <Suspense fallback={<div className="p-6"><Skeleton label="Loading page..." rows={5} /></div>}><AdminShell /></Suspense>
  }
  return (
    <LiveUpdatesProvider>
      <OrganizationProvider>
        <AppShell />
      </OrganizationProvider>
    </LiveUpdatesProvider>
  )
}

function App() {
  return (
    <QueryProvider>
      <ConfirmProvider>
      <ToastProvider>
      <AuthProvider>
        <BrowserRouter>
          <Routes>
            <Route path="/" element={<PublicLandingPage />} />
            <Route path="/create-organization" element={<CreateOrganizationEntryPage />} />
            <Route path="/submit-complaint" element={<ComplaintPortalEntryPage />} />
            <Route path="/login" element={<LoginPage />} />
            <Route path="/session-expired" element={<Suspense fallback={null}><ErrorPage kind="session-expired" standalone /></Suspense>} />
            <Route path="/server-error" element={<Suspense fallback={null}><ErrorPage kind="server-error" standalone /></Suspense>} />
            <Route path="/track" element={<Suspense fallback={<p role="status">Loading…</p>}><TrackComplaintPage /></Suspense>} />
            <Route path="/register" element={<RegistrationPage />} />
            <Route path="/verify-email" element={<VerifyEmailPage />} />
            <Route path="/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/resend-verification" element={<ForgotPasswordPage key="verification" verification />} />
            <Route path="/reset-password" element={<ResetPasswordPage />} />
            <Route path="/recover" element={<RecoverAccountPage />} />
            <Route path="/accept-invitation" element={<AcceptInvitationPage />} />
            <Route path="/public/organizations/:slug" element={<PublicComplaintPortalPage />} />
            {(['privacy', 'terms'] as const).flatMap((kind) =>
              [`/legal/${kind}`, `/public/organizations/:slug/${kind}`].map((path) => (
                <Route key={path} path={path}
                  element={<Suspense fallback={<p role="status">Loading…</p>}><LegalPage key={kind} kind={kind} /></Suspense>} />
              )))}
            <Route path="/public/complaints/:reference/confirmation" element={<PublicComplaintConfirmationPage />} />
            <Route path="/public/complaints/:reference/track" element={<PublicComplaintTrackingPage />} />
            <Route
              path="/*"
              element={
                <ProtectedRoute>
                  <SignedInArea />
                </ProtectedRoute>
              }
            />
          </Routes>
        </BrowserRouter>
      </AuthProvider>
      </ToastProvider>
      </ConfirmProvider>
    </QueryProvider>
  )
}

export default App
