import { useEffect, useState } from 'react'
import { usePageTitle } from '../components/ui/usePageTitle'
import { useConfirm } from '../components/ui'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import {
  Building2,
  Mail,
  RefreshCw,
  ShieldCheck,
  UserMinus,
  UserPlus,
  Users,
} from 'lucide-react'
import {
  changeMemberRole,
  createInvitation,
  deactivateMember,
  getInvitations,
  getMembershipHistory,
  getOrganizationMembers,
  getSubmissionSettings,
  reactivateMember,
  revokeInvitation,
  transferOwnership,
  updateSubmissionSettings,
  type OrganizationInvitation,
  type OrganizationMember,
  type SubmissionSettings,
} from '../api/organization-admin'
import { useActiveOrganization } from '../stores/organizations/useActiveOrganization'
import { canAdminister, getWorkspaceRole, workspaceRoleLabel } from '../stores/organizations/workspaceRoles'
import { useAuth } from '../stores/auth/useAuth'
import { Link, useLocation } from 'react-router'
import { formatWorkspaceDate } from '../components/workspaceDate'

function getErrorMessage(error: unknown, fallback: string): string {
  if (!axios.isAxiosError(error)) return fallback
  const data = error.response?.data as { message?: string } | undefined
  if (data?.message) return data.message
  if (error.response?.status === 403) return 'You do not have permission to perform this action.'
  if (error.response?.status === 409) return 'This operation conflicts with the current organization state.'
  if (error.response?.status === 429) return 'Too many requests. Please try again later.'
  return fallback
}

function assignableRole(role: string) {
  switch (getWorkspaceRole(role)) {
    case 'administrator': return 'OrganizationAdministrator'
    case 'handler': return 'ComplaintHandler'
    case 'complainant': return 'Complainant'
    default: return ''
  }
}

export default function OrganizationSettingsPage() {
  usePageTitle('Settings')
  const confirm = useConfirm()
  const queryClient = useQueryClient()
  const { hash } = useLocation()
  const { activeOrganization } = useActiveOrganization()
  const organizationId = activeOrganization?.id
  const role = getWorkspaceRole(activeOrganization?.role)
  const canManage = canAdminister(role)
  const isOwner = role === 'owner'
  const { user } = useAuth()
  const [historyOpen, setHistoryOpen] = useState(false)
  const [historyPage, setHistoryPage] = useState(1)
  const history = useQuery({
    queryKey: ['organization', organizationId, 'membership-history', historyPage],
    queryFn: () => getMembershipHistory(organizationId!, historyPage),
    enabled: !!organizationId && canManage && historyOpen,
  })

  const [settings, setSettings] = useState<SubmissionSettings | null>(null)
  const [members, setMembers] = useState<OrganizationMember[]>([])
  const [invitations, setInvitations] = useState<OrganizationInvitation[]>([])
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [success, setSuccess] = useState<string | null>(null)
  const [inviteEmail, setInviteEmail] = useState('')
  const [inviteRole, setInviteRole] = useState<'OrganizationAdministrator' | 'ComplaintHandler' | 'Complainant'>('ComplaintHandler')

  // Mirrors the server rules: the owner and your own membership cannot be changed here,
  // and only the owner can change an administrator.
  function canChangeMember(member: OrganizationMember) {
    const memberRole = getWorkspaceRole(member.role)
    return memberRole !== 'owner' && member.userId !== user?.id && (isOwner || memberRole !== 'administrator')
  }

  async function loadData() {
    if (!organizationId || !canManage) {
      setLoading(false)
      return
    }

    setLoading(true)
    setError(null)
    try {
      const [submissionSettings, memberRows, invitationRows] = await Promise.all([
        getSubmissionSettings(organizationId),
        getOrganizationMembers(organizationId),
        getInvitations(organizationId),
      ])
      setSettings(submissionSettings)
      setMembers(memberRows)
      setInvitations(invitationRows)
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to load organization settings.'))
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    if (!organizationId || !canManage) {
      queueMicrotask(() => setLoading(false))
      return
    }

    void Promise.resolve().then(async () => {
      setLoading(true)
      setError(null)
      try {
        const [submissionSettings, memberRows, invitationRows] = await Promise.all([
          getSubmissionSettings(organizationId),
          getOrganizationMembers(organizationId),
          getInvitations(organizationId),
        ])
        setSettings(submissionSettings)
        setMembers(memberRows)
        setInvitations(invitationRows)
      } catch (caught: unknown) {
        setError(getErrorMessage(caught, 'Unable to load organization settings.'))
      } finally {
        setLoading(false)
      }
    })
  }, [organizationId, canManage])

  useEffect(() => {
    if (!loading && (hash === '#submission' || hash === '#invitations')) {
      const section = document.getElementById(hash.slice(1))
      section?.focus()
    }
  }, [hash, loading])

  async function saveSettings(next: SubmissionSettings) {
    if (!organizationId) return
    setBusy(true)
    setError(null)
    setSuccess(null)
    try {
      const saved = await updateSubmissionSettings(organizationId, next)
      setSettings(saved)
      void queryClient.invalidateQueries({ queryKey: ['organizations'] })
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'setup-intake'] })
      setSuccess('Complaint submission settings saved.')
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to save submission settings.'))
    } finally {
      setBusy(false)
    }
  }

  async function updateRole(member: OrganizationMember, roleName: string) {
    if (!organizationId) return
    setBusy(true)
    setError(null)
    setSuccess(null)
    try {
      await changeMemberRole(organizationId, member.membershipId, roleName)
      await loadData()
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'membership-history'] })
      setSuccess(`${member.fullName}'s role was updated.`)
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to change the member role.'))
    } finally {
      setBusy(false)
    }
  }

  async function deactivate(member: OrganizationMember) {
    if (!organizationId) return
    if (!await confirm({ title: 'Deactivate member?', message: `${member.fullName} loses access. Their history is kept.`, confirmLabel: 'Deactivate', destructive: true })) return
    setBusy(true)
    setError(null)
    try {
      await deactivateMember(organizationId, member.membershipId)
      await loadData()
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'membership-history'] })
      setSuccess(`${member.fullName} was deactivated.`)
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to deactivate this member.'))
    } finally {
      setBusy(false)
    }
  }

  async function reactivate(member: OrganizationMember) {
    if (!organizationId) return
    setBusy(true)
    setError(null)
    try {
      await reactivateMember(organizationId, member.membershipId)
      await loadData()
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'membership-history'] })
      setSuccess(`${member.fullName} was reactivated.`)
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to reactivate this member.'))
    } finally {
      setBusy(false)
    }
  }

  async function transfer(member: OrganizationMember) {
    if (!organizationId) return
    if (!await confirm({ title: 'Transfer ownership?', message: `${member.fullName} becomes the organization owner. This is a permanent administration change.`, confirmLabel: 'Transfer ownership', destructive: true })) return
    setBusy(true)
    setError(null)
    try {
      await transferOwnership(organizationId, member.membershipId)
      await loadData()
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'membership-history'] })
      setSuccess(`Ownership was transferred to ${member.fullName}.`)
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to transfer ownership.'))
    } finally {
      setBusy(false)
    }
  }

  async function inviteMember() {
    if (!organizationId || !/^[^@]+@[^@]+\.[^@]+$/.test(inviteEmail.trim())) {
      setError('Enter a valid email address.')
      return
    }
    setBusy(true)
    setError(null)
    setSuccess(null)
    try {
      await createInvitation(organizationId, inviteEmail.trim(), inviteRole)
      setInviteEmail('')
      await loadData()
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'membership-history'] })
      setSuccess('Invitation sent. Its status will change when the recipient accepts it.')
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to create this invitation.'))
    } finally {
      setBusy(false)
    }
  }

  async function revokeInvitationRow(invitation: OrganizationInvitation) {
    if (!organizationId) return
    if (!await confirm({ title: 'Revoke invitation?', message: `The invitation sent to ${invitation.email} stops working.`, confirmLabel: 'Revoke', destructive: true })) return
    setBusy(true)
    setError(null)
    try {
      await revokeInvitation(organizationId, invitation.id)
      await loadData()
      void queryClient.invalidateQueries({ queryKey: ['organization', organizationId, 'membership-history'] })
      setSuccess(`The invitation for ${invitation.email} was revoked.`)
    } catch (caught: unknown) {
      setError(getErrorMessage(caught, 'Unable to revoke the invitation.'))
    } finally {
      setBusy(false)
    }
  }

  if (!activeOrganization) {
    return <div className="rounded-xl border border-slate-200 bg-white p-6 text-sm text-slate-600">Select an organization to manage settings.</div>
  }

  if (!canManage) {
    return <div role="alert" className="rounded-xl border border-amber-200 bg-amber-50 p-6 text-amber-900">This account cannot manage organization settings or memberships.</div>
  }

  return (
    <div className="mx-auto max-w-6xl space-y-6">
      <div className="flex flex-wrap gap-3">
        <Link to="/settings/setup" className="workspace-secondary">Organization setup</Link>
        <Link to="/settings/profile" className="workspace-secondary">Organization profile</Link>
        <Link to="/settings/priorities" className="workspace-secondary">Complaint priorities</Link>
        <Link to="/settings/configuration" className="inline-flex items-center rounded-xl border border-tint-border bg-tint px-4 py-3 text-sm font-semibold text-link">
          Manage departments, categories and SLA policy
        </Link>
        <Link to="/settings/workflows" className="inline-flex items-center rounded-xl border border-tint-border bg-tint px-4 py-3 text-sm font-semibold text-link">
          Manage workflows
        </Link>
      </div>

      <header>
        <p className="text-sm font-medium text-link">Organization administration</p>
        <h1 className="mt-2 text-3xl font-semibold tracking-tight text-slate-900">{activeOrganization.name}</h1>
        <p className="mt-2 text-sm text-slate-600">Manage intake, members and invitations for this organization.</p>
      </header>

      {error && <div role="alert" className="rounded-xl border border-red-200 bg-red-50 p-4 text-sm text-red-700">{error}</div>}
      {success && <div role="status" className="rounded-xl border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-800">{success}</div>}

      {loading ? (
        <div role="status" className="rounded-xl border border-slate-200 bg-white p-6 text-sm text-slate-600">Loading organization settings...</div>
      ) : (
        <>
          {settings && (
            <section id="submission" tabIndex={-1} className="scroll-mt-28 rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
              <div className="flex items-center gap-3"><div className="rounded-xl bg-tint p-2.5 text-link"><Building2 size={20} aria-hidden="true" /></div><div><h2 className="font-semibold text-slate-900">Complaint submission settings</h2><p className="text-sm text-slate-500">Control which public submission channels are enabled.</p></div></div>
              <div className="mt-5 grid gap-4 sm:grid-cols-2">
                <label className="flex cursor-pointer items-start gap-3 rounded-xl border border-slate-200 p-4"><input type="checkbox" checked={settings.allowRegisteredSubmissions} disabled={busy} onChange={(event) => setSettings({ ...settings, allowRegisteredSubmissions: event.target.checked })} className="mt-1" /><span><span className="block text-sm font-semibold text-slate-800">Registered submissions</span><span className="mt-1 block text-xs text-slate-500">Allow accounts with a verified email to submit.</span></span></label>
                <label className="flex cursor-pointer items-start gap-3 rounded-xl border border-slate-200 p-4"><input type="checkbox" checked={settings.allowGuestSubmissions} disabled={busy} onChange={(event) => setSettings({ ...settings, allowGuestSubmissions: event.target.checked })} className="mt-1" /><span><span className="block text-sm font-semibold text-slate-800">Guest submissions</span><span className="mt-1 block text-xs text-slate-500">Require a name and email, and issue a tracking credential.</span></span></label>
                <label className="flex cursor-pointer items-start gap-3 rounded-xl border border-slate-200 p-4">
                  <input type="checkbox" checked={settings.allowAnonymousSubmissions ?? false} disabled={busy}
                    onChange={(event) => setSettings({ ...settings, allowAnonymousSubmissions: event.target.checked })} className="mt-1" />
                  <span><span className="block text-sm font-semibold text-slate-800">Anonymous submissions</span>
                    <span className="mt-1 block text-xs text-slate-500">Issue a tracking credential without collecting contact details.</span></span>
                </label>
                <label className="rounded-xl border border-slate-200 p-4">
                  <span className="block text-sm font-semibold text-slate-800">Anonymous content retention (days)</span>
                  <input type="number" min={1} max={3650} step={1} disabled={busy}
                    value={settings.anonymousRetentionDays ?? 365}
                    onChange={(event) => setSettings({ ...settings, anonymousRetentionDays: Number(event.target.value) })}
                    className="form-input mt-2" />
                  <span className="mt-1 block text-xs text-slate-500">Applies to existing and future anonymous complaints. Expired content is removed.</span>
                </label>
              </div>
              <button type="button" disabled={busy || (settings.anonymousRetentionDays !== undefined && (settings.anonymousRetentionDays < 1 || settings.anonymousRetentionDays > 3650 || !Number.isInteger(settings.anonymousRetentionDays)))} onClick={() => void saveSettings(settings)} className="primary-button mt-5">{busy ? 'Saving...' : 'Save submission settings'}<ShieldCheck size={16} aria-hidden="true" /></button>
            </section>
          )}

          <section className="rounded-2xl border border-slate-200 bg-white shadow-sm">
            <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-100 px-6 py-5"><div className="flex items-center gap-3"><Users size={20} className="text-link" aria-hidden="true" /><div><h2 className="font-semibold text-slate-900">Members</h2><p className="text-sm text-slate-500">Active and inactive organization memberships.</p></div></div><button type="button" disabled={busy} onClick={() => void loadData()} className="inline-flex items-center gap-2 rounded-lg border border-slate-200 px-3 py-2 text-sm font-medium text-slate-700"><RefreshCw size={15} aria-hidden="true" />Refresh</button></div>
            <div className="overflow-x-auto"><table className="stack-table w-full min-w-[760px] text-left text-sm"><thead className="bg-slate-50 text-xs uppercase text-slate-500"><tr><th className="px-6 py-4">Member</th><th className="px-6 py-4">Role</th><th className="px-6 py-4">Status</th><th className="px-6 py-4">Actions</th></tr></thead><tbody className="divide-y divide-slate-100">{members.map((member) => (
              <tr key={member.membershipId}>
                <td data-label="Member" className="px-6 py-4"><p className="font-semibold text-slate-900">{member.fullName}</p><p className="mt-1 text-xs text-slate-500">{member.email}</p></td>
                <td data-label="Role" className="px-6 py-4">{canChangeMember(member)
                  ? <select aria-label={`Role for ${member.fullName}`} value={assignableRole(member.role)} disabled={busy || !member.isActive} onChange={(event) => void updateRole(member, event.target.value)} className="rounded-lg border border-slate-300 px-3 py-2 text-sm">{assignableRole(member.role) === '' && <option value="" disabled>{workspaceRoleLabel[getWorkspaceRole(member.role)]}</option>}{(isOwner || getWorkspaceRole(member.role) === 'administrator') && <option value="OrganizationAdministrator">Organization Administrator</option>}<option value="ComplaintHandler">Complaint Handler</option><option value="Complainant">Complainant</option></select>
                  : <span className="font-medium text-slate-800">{workspaceRoleLabel[getWorkspaceRole(member.role)]}{member.userId === user?.id ? ' (you)' : ''}</span>}</td>
                <td data-label="Status" className="px-6 py-4"><span className={`rounded-full px-3 py-1 text-xs font-semibold ${member.isActive ? 'bg-emerald-50 text-emerald-700' : 'bg-slate-100 text-slate-600'}`}>{member.isActive ? 'Active' : 'Inactive'}</span></td>
                <td data-label="Actions" className="px-6 py-4"><div className="flex flex-wrap gap-2">{!canChangeMember(member) ? null : member.isActive ? <button type="button" disabled={busy} onClick={() => void deactivate(member)} className="inline-flex items-center gap-1 rounded-lg border border-red-200 px-3 py-2 text-xs font-semibold text-red-700"><UserMinus size={14} aria-hidden="true" />Deactivate</button> : <button type="button" disabled={busy} onClick={() => void reactivate(member)} className="inline-flex items-center gap-1 rounded-lg border border-emerald-200 px-3 py-2 text-xs font-semibold text-emerald-700"><UserPlus size={14} aria-hidden="true" />Reactivate</button>} {isOwner && member.isActive && getWorkspaceRole(member.role) !== 'owner' && <button type="button" disabled={busy} onClick={() => void transfer(member)} className="rounded-lg border border-tint-border px-3 py-2 text-xs font-semibold text-link">Transfer ownership</button>}</div></td>
              </tr>
            ))}</tbody></table></div>
          </section>

          <section id="invitations" tabIndex={-1} className="scroll-mt-28 rounded-2xl border border-slate-200 bg-white shadow-sm">
            <div className="border-b border-slate-100 px-6 py-5"><h2 className="font-semibold text-slate-900">Invite a member</h2></div>
            <div className="grid gap-4 px-6 py-5 sm:grid-cols-[1fr_220px_auto] sm:items-end"><div><label htmlFor="invite-email" className="mb-2 block text-sm font-medium text-slate-700">Email address</label><div className="relative"><Mail size={16} aria-hidden="true" className="pointer-events-none absolute left-3 top-3 text-slate-400" /><input id="invite-email" type="email" value={inviteEmail} onChange={(event) => setInviteEmail(event.target.value)} className="form-input pl-10" /></div></div><div><label htmlFor="invite-role" className="mb-2 block text-sm font-medium text-slate-700">Role</label><select id="invite-role" value={inviteRole} onChange={(event) => setInviteRole(event.target.value as typeof inviteRole)} className="form-input"><option value="OrganizationAdministrator" disabled={!isOwner}>Organization Administrator</option><option value="ComplaintHandler">Complaint Handler</option><option value="Complainant">Complainant</option></select></div><button type="button" disabled={busy || !inviteEmail.trim()} onClick={() => void inviteMember()} className="primary-button">{busy ? 'Working...' : 'Send invitation'}</button></div>
            <div className="border-t border-slate-100 px-6 py-5">
              <h3 className="text-sm font-semibold text-slate-800">Recent invitations</h3>
              {invitations.length === 0 ? <p className="mt-3 text-sm text-slate-500">No invitations have been sent.</p> : (
                <ul className="mt-3 divide-y divide-slate-100">
                  {invitations.map((invitation) => (
                    <li key={invitation.id} className="flex flex-wrap items-center justify-between gap-3 py-3">
                      <div>
                        <p className="text-sm font-medium text-slate-800">{invitation.email}</p>
                        <p className="mt-1 text-xs text-slate-600">
                          {workspaceRoleLabel[getWorkspaceRole(invitation.role)]} · {invitation.status}
                          {invitation.status === 'Accepted' && invitation.acceptedAt && ` on ${formatWorkspaceDate(invitation.acceptedAt)}`}
                          {invitation.status === 'Pending' && ` · Expires ${formatWorkspaceDate(invitation.expiresAt)}`}
                        </p>
                      </div>
                      {invitation.status === 'Pending' && (isOwner || getWorkspaceRole(invitation.role) !== 'administrator') && <button type="button" disabled={busy} onClick={() => void revokeInvitationRow(invitation)}
                        className="rounded-lg border border-red-200 px-3 py-2 text-xs font-semibold text-red-700">Revoke</button>}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </section>
          <section className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
            <h2 className="font-semibold text-slate-900">Membership history</h2>
            <button type="button" className="workspace-secondary mt-3"
              aria-expanded={historyOpen} onClick={() => { setHistoryOpen(!historyOpen); setHistoryPage(1) }}>
              {historyOpen ? 'Hide membership history' : 'View membership history'}
            </button>
            {historyOpen && (history.isPending ? <p role="status">Loading membership history…</p>
              : history.isError ? <p role="alert">Unable to load membership history.</p>
                : <>
                  {history.data.items.length ? <ul className="mt-3 divide-y divide-slate-100">{history.data.items.map((item) => (
                    <li className="py-2 text-sm" key={item.id}>
                      <p>{item.eventType.replace(/([a-z])([A-Z])/g, '$1 $2')}</p>
                      <p className="workspace-meta">
                        {formatWorkspaceDate(item.occurredAt, true)}
                        {item.targetEmail ? ` · ${item.targetEmail}`
                          : item.targetUserId ? ` · ${members.find((member) => member.userId === item.targetUserId)?.fullName ?? `Account ${item.targetUserId}`}` : ''}
                      </p>
                    </li>
                  ))}</ul> : <p className="workspace-meta mt-3">No membership events recorded.</p>}
                  <div className="mt-3 flex gap-2">
                    <button type="button" className="workspace-secondary" disabled={historyPage === 1}
                      onClick={() => setHistoryPage(historyPage - 1)}>Previous</button>
                    <button type="button" className="workspace-secondary" disabled={historyPage * history.data.pageSize >= history.data.totalCount}
                      onClick={() => setHistoryPage(historyPage + 1)}>Next</button>
                  </div>
                </>)}
          </section>
        </>
      )}
    </div>
  )
}
