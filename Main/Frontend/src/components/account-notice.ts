/** Carries one message from a signed-in page to the sign-in page. */
export const accountNoticeKey = 'ccms.accountNotice'

export function takeAccountNotice(): string | null {
  try {
    const notice = sessionStorage.getItem(accountNoticeKey)
    sessionStorage.removeItem(accountNoticeKey)
    return notice
  } catch { return null }
}
