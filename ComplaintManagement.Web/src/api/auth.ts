import { apiClient } from './client'

export interface LoginRequest {
  email: string
  password: string
}

export interface AuthenticatedUser {
  id: number
  fullName: string
  email: string
}

export interface LoginResponse {
  accessToken: string
  tokenType: string
  expiresAt: string
  user: AuthenticatedUser
}

export interface RegisterRequest {
  fullName: string
  email: string
  password: string
  confirmPassword: string
  continueTo?: string
  invitationToken?: string
}

export interface RegisterResponse {
  message: string
  email: string
  emailConfirmed: boolean
}

export interface ConfirmEmailRequest {
  userId: string
  token: string
}

export interface MessageResponse {
  message: string
}

export interface OrganizationMembership {
  id: number
  name: string
  slug: string
  allowRegisteredSubmissions?: boolean
  setupCompletedAt?: string | null
  role: string
  permissions?: string[]
  joinedAt: string
}

export async function login(request: LoginRequest): Promise<LoginResponse> {
  const response = await apiClient.post<LoginResponse>('/auth/login', request)
  return response.data
}

export async function register(
  request: RegisterRequest,
): Promise<RegisterResponse> {
  const response = await apiClient.post<RegisterResponse>(
    '/auth/register',
    request,
  )
  return response.data
}

export async function confirmEmail(
  request: ConfirmEmailRequest,
): Promise<MessageResponse> {
  const response = await apiClient.post<MessageResponse>(
    '/auth/confirm-email',
    request,
  )
  return response.data
}

export interface ForgotPasswordRequest {
  email: string
}

export interface ResetPasswordRequest {
  userId: string
  token: string
  newPassword: string
  confirmPassword: string
}

export async function forgotPassword(
  request: ForgotPasswordRequest,
): Promise<MessageResponse> {
  const response = await apiClient.post<MessageResponse>(
    '/auth/forgot-password',
    request,
  )
  return response.data
}

export async function resendVerification(email: string): Promise<MessageResponse> {
  const response = await apiClient.post<MessageResponse>('/auth/resend-verification', { email })
  return response.data
}

export async function resetPassword(
  request: ResetPasswordRequest,
): Promise<MessageResponse> {
  const response = await apiClient.post<MessageResponse>(
    '/auth/reset-password',
    request,
  )
  return response.data
}

export async function getOrganizations(): Promise<OrganizationMembership[]> {
  return (await getAccountContext()).memberships
}

export async function createOrganization(name: string, slug: string,
  profile: { description?: string; website?: string; publicContactEmail?: string } = {},
): Promise<OrganizationMembership> {
  const response = await apiClient.post<OrganizationMembership>('/organizations', { name, slug, ...profile })
  return response.data
}

export interface AccountContext extends AuthenticatedUser {
  emailConfirmed: boolean
  isActive: boolean
  memberships: OrganizationMembership[]
}

export async function getAccountContext(): Promise<AccountContext> {
  return (await apiClient.get<AccountContext>('/me')).data
}

export async function updateProfile(fullName: string): Promise<AuthenticatedUser> {
  return (await apiClient.patch<AuthenticatedUser>('/me/profile', { fullName })).data
}

export async function changePassword(currentPassword: string, newPassword: string): Promise<void> {
  await apiClient.post('/me/password', { currentPassword, newPassword })
}

export async function revokeSessions(): Promise<void> {
  await apiClient.post('/me/sessions/revoke')
}

export async function completeOrganizationSetup(organizationId: number) {
  return (await apiClient.post<{ setupCompletedAt: string }>(`/organizations/${organizationId}/setup/complete`)).data
}
