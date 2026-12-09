// Sample data made through the real API, for the checks that need every screen to have something on it.
import { deflateSync, crc32 } from 'node:zlib'
import { mailTo, password, stack, url } from './helpers'

export interface Sample {
  people: { owner: string, handler: string, complainant: string }
  organizationId: number
  complaintId: number
  slug: string
  guest: { reference: string, token: string }
}

// The API's answers are only read for the few values used below.
// eslint-disable-next-line @typescript-eslint/no-explicit-any
async function api(route: string, options: { method?: string, token?: string, body?: unknown, form?: FormData, headers?: Record<string, string> } = {}): Promise<any> {
  const { method = 'GET', token, body, form, headers = {} } = options
  const send = () => fetch(url('/api' + route), {
    method,
    headers: { ...(token && { Authorization: `Bearer ${token}` }), ...(body !== undefined && { 'Content-Type': 'application/json' }), ...headers },
    body: form ?? (body === undefined ? undefined : JSON.stringify(body)),
  })
  let response = await send()
  // The journeys share this address, so a limit may be full for a short while.
  for (let attempt = 0; response.status === 429 && attempt < 7; attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 10_000))
    response = await send()
  }
  const text = await response.text()
  if (!response.ok) throw new Error(`${method} ${route} -> ${response.status} ${text.slice(0, 300)}`)
  return text ? JSON.parse(text) : undefined
}

export const login = async (email: string, secret = password): Promise<string> =>
  (await api('/auth/login', { method: 'POST', body: { email, password: secret } })).accessToken

/** The organization's first own terms, which its members then have to accept. */
export async function publishTerms(owner: string, organizationId: number) {
  const token = await login(owner)
  await api(`/organizations/${organizationId}/legal/terms`, { method: 'POST', token, body: { body: '## Using this service\n\nBe truthful and respectful.', confirmed: true, basedOnVersion: 0 } })
}

/** The platform administrator, whether or not an earlier journey has already changed the starting password. */
export async function readyAdministrator(): Promise<{ email: string, userId: number }> {
  const { adminEmail, adminPassword } = stack()
  let token = await login(adminEmail).catch(() => undefined)
  if (!token) {
    const starting = await login(adminEmail, adminPassword)
    await api('/me/password', { method: 'POST', token: starting, body: { currentPassword: adminPassword, newPassword: password, confirmPassword: password } })
    token = await login(adminEmail)
  }
  const pending = await api('/me/terms', { token })
  const documents = Array.isArray(pending) ? pending : pending.items ?? []
  if (documents.length) await api('/me/terms/accept', { method: 'POST', token, body: { versionKeys: documents.map((d: { versionKey: string }) => d.versionKey) } })
  return { email: adminEmail, userId: (await api('/me', { token })).id }
}

export async function seed(run: string): Promise<Sample> {
  const slug = `lake-utilities-${run}`
  const terms = (await api('/public/legal/terms')).versionKey

  async function account(fullName: string, email: string) {
    await api('/auth/register', { method: 'POST', body: { fullName, email, password, confirmPassword: password, acceptedTerms: terms } })
    const link = new URL(await mailTo(email, /href="([^"]*\/verify-email[^"]*)"/))
    const params = new URLSearchParams(link.hash.slice(1) || link.search)
    await api('/auth/confirm-email', { method: 'POST', body: { userId: params.get('userId'), token: params.get('token') } })
  }

  const people = { owner: `olivia-${run}@example.invalid`, handler: `hanna-${run}@example.invalid`, complainant: `chanda-${run}@example.invalid` }
  await account('Olivia Owner', people.owner)
  await account('Hanna Handler', people.handler)
  await account('Chanda Complainant', people.complainant)
  const owner = await login(people.owner)
  const created = await api('/organizations', { method: 'POST', token: owner, body: { name: 'Lake Utilities', slug, description: 'Water and street services.' } })
  const organizationId = created.id ?? created.organizationId
  const org = `/organizations/${organizationId}`
  await api(`${org}/workflows/publish`, { method: 'POST', token: owner, body: { useStandard: true } })
  await api(`${org}/complaint-submission-settings`, { method: 'PUT', token: owner, body: { allowRegisteredSubmissions: true, allowGuestSubmissions: true, allowAnonymousSubmissions: true, anonymousRetentionDays: 365 } })
  await api(`${org}/setup/complete`, { method: 'POST', token: owner })
  await api(`${org}/categories`, { method: 'POST', token: owner, body: { name: 'Water', code: 'WATER', description: 'Leaks and supply' } })
  await api(`${org}/departments`, { method: 'POST', token: owner, body: { name: 'Operations', code: 'OPS', description: 'Field teams' } })

  await api(`${org}/invitations`, { method: 'POST', token: owner, body: { email: people.handler, role: 'ComplaintHandler' } })
  const invitation = new URL(await mailTo(people.handler, /href="([^"]*\/accept-invitation[^"]*)"/))
  const handler = await login(people.handler)
  await api('/organizations/invitations/accept', { method: 'POST', token: handler, body: { token: new URLSearchParams(invitation.hash.slice(1) || invitation.search).get('token') } })
  const members = await api(`${org}/members`, { token: owner })
  const handlerId = (members.items ?? members).find((m: { email: string }) => m.email === people.handler).userId

  const complainant = await login(people.complainant)
  const registered = await api(`/public/organizations/${slug}/complaints`, { method: 'POST', token: complainant, body: { submissionMode: 'registered', subject: 'Street light is broken', description: 'The light outside number 12 has been off for a week.', acceptedTerms: (await api(`/public/organizations/${slug}/legal/terms`)).versionKey } })
  const guestTerms = (await api(`/public/organizations/${slug}/legal/terms`)).versionKey
  const guest = await api(`/public/organizations/${slug}/complaints`, { method: 'POST', body: { submissionMode: 'guest', guestName: 'Grace Guest', guestEmail: 'grace@example.invalid', subject: 'Water leak on the main road', description: 'Water has been running since Monday near the market.', acceptedTerms: guestTerms } })
  await api(`/public/organizations/${slug}/complaints`, { method: 'POST', body: { submissionMode: 'anonymous', subject: 'Rubbish not collected', description: 'Bins have not been emptied for two weeks.', acceptedTerms: guestTerms } })

  const list = await api(`${org}/complaints?pageSize=50`, { token: owner })
  const ids = Object.fromEntries((list.items ?? list).map((c: { subject: string, id: number }) => [c.subject, c.id]))
  const first = ids['Street light is broken']
  await api(`${org}/complaints/${first}/assignment`, { method: 'PATCH', token: owner, body: { assignedToUserId: handlerId } })
  await api(`${org}/complaints/${first}/messages`, { method: 'POST', token: handler, body: { body: 'A technician will visit on Thursday.', messageType: 'PublicReply' } })
  await api(`${org}/complaints/${first}/messages`, { method: 'POST', token: owner, body: { body: 'Spare lamp is in stock.', messageType: 'InternalNote' } })
  await api(`/public/complaints/${registered.reference}/messages`, { method: 'POST', token: complainant, body: { body: 'Thank you, I will be at home.' } })

  const chunk = (type: string, data: Buffer) => { const body = Buffer.concat([Buffer.from(type), data]); const size = Buffer.alloc(4); size.writeUInt32BE(data.length); const sum = Buffer.alloc(4); sum.writeUInt32BE(crc32(body)); return Buffer.concat([size, body, sum]) }
  const header = Buffer.alloc(13); header.writeUInt32BE(32, 0); header.writeUInt32BE(32, 4); header[8] = 8; header[9] = 2
  const png = Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', header), chunk('IDAT', deflateSync(Buffer.alloc(32 * 97, 0))), chunk('IEND', Buffer.alloc(0))])
  async function upload(route: string, name: string, content: Buffer, token?: string, headers?: Record<string, string>) {
    const form = new FormData()
    form.append('file', new Blob([new Uint8Array(content)]), name)
    return api(route, { method: 'POST', token, form, headers })
  }
  await upload(`${org}/complaints/${first}/attachments?visibility=Public`, 'light.png', png, owner)
  await upload(`${org}/complaints/${first}/attachments?visibility=Internal`, 'quote.pdf', Buffer.from('%PDF-1.4\n% sample quote\n%%EOF\n'), owner)
  await upload(`/public/complaints/${guest.reference}/attachments`, 'notes.txt', Buffer.from('Leak is beside the third kiosk.\n'.repeat(2000)), undefined, { 'X-Guest-Access-Token': guest.guestAccessToken })

  return { people, organizationId, complaintId: first, slug, guest: { reference: guest.reference, token: guest.guestAccessToken } }
}
