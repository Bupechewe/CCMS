export type WorkspaceRole = 'owner' | 'administrator' | 'handler' | 'complainant' | 'member' | 'none'

const roleNames: Record<string, WorkspaceRole> = {
  OWNER: 'owner',
  ORGANIZATIONADMINISTRATOR: 'administrator',
  'ORGANIZATION ADMINISTRATOR': 'administrator',
  ADMIN: 'administrator',
  COMPLAINTHANDLER: 'handler',
  'COMPLAINT HANDLER': 'handler',
  AGENT: 'handler',
  MANAGER: 'handler',
  COMPLAINANT: 'complainant',
  MEMBER: 'member',
}

export function getWorkspaceRole(role?: string): WorkspaceRole {
  return roleNames[role?.trim().toUpperCase() ?? ''] ?? 'none'
}

export function canAdminister(role: WorkspaceRole): role is 'owner' | 'administrator' {
  return role === 'owner' || role === 'administrator'
}

export const workspaceRoleLabel: Record<WorkspaceRole, string> = {
  owner: 'Organization owner',
  administrator: 'Organization administrator',
  handler: 'Complaint handler',
  complainant: 'Complainant',
  member: 'Organization member',
  none: 'Personal workspace',
}
