/** Pages where a link may name the organization to open, such as the link in a notification e-mail. */
export function acceptsOrganizationParameter(pathname: string): boolean {
  return pathname === '/dashboard' || pathname === '/settings/setup' || /^\/complaints\/\d+$/.test(pathname)
}
