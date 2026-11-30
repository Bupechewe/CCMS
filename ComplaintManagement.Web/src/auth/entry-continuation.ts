const invitationKey = 'ccms.pending-invitation'
const continuationKey = 'ccms.registration-destination'

export function entryDestination(value: unknown): string | undefined {
  return typeof value === 'string' &&
    (value === '/organizations/new' || value === '/accept-invitation' ||
      /^\/public\/organizations\/[a-z0-9]+(?:-[a-z0-9]+)*$/.test(value)) ? value : undefined
}

export function getPendingInvitation() {
  try {
    const saved = sessionStorage.getItem(invitationKey)
    if (!saved) return ''
    const invitation = JSON.parse(saved) as { token: string; expiresAt: number }
    if (invitation.expiresAt > Date.now()) return invitation.token
    sessionStorage.removeItem(invitationKey)
  } catch { /* Direct invitation links also work with storage disabled. */ }
  return ''
}

export function rememberInvitation(token: string, expiresAt?: string) {
  try {
    if (token) sessionStorage.setItem(invitationKey, JSON.stringify({
      token,
      expiresAt: expiresAt
        ? Date.parse(/(?:Z|[+-]\d{2}:\d{2})$/i.test(expiresAt) ? expiresAt : expiresAt + 'Z')
        : Date.now() + 7 * 24 * 60 * 60 * 1000,
    }))
    else sessionStorage.removeItem(invitationKey)
  } catch { /* The current page still has the invitation. */ }
}

export function rememberRegistrationDestination(value?: string) {
  try {
    if (value) sessionStorage.setItem(continuationKey, value)
    else sessionStorage.removeItem(continuationKey)
  } catch { /* Verification emails also carry the continuation. */ }
}

export function registrationDestination() {
  try { return entryDestination(sessionStorage.getItem(continuationKey)) }
  catch { return undefined }
}
