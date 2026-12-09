import { expect, type APIRequestContext, type Page } from '@playwright/test'
import { readdirSync, readFileSync } from 'node:fs'
import path from 'node:path'

export const stack = () => JSON.parse(process.env.CCMS_STACK!) as {
  webUrl: string, adminEmail: string, adminPassword: string, mailFolder: string
}

export const password = 'Journey-Pass-1a'
export const url = (route: string) => stack().webUrl + route

interface Mail { recipients: string[], subject: string, html: string }

/** The newest message to this address whose body matches, waiting for it to arrive. */
export async function mailTo(email: string, pattern: RegExp): Promise<string> {
  let found: string | undefined
  await expect.poll(() => {
    const folder = stack().mailFolder
    for (const file of readdirSync(folder).sort().reverse()) {
      let mail: Mail
      try { mail = JSON.parse(readFileSync(path.join(folder, file), 'utf8')) } catch { continue }
      const match = mail.recipients.includes(email.toLowerCase())
        && pattern.exec(mail.html.replaceAll('&amp;', '&').replaceAll('&#x2B;', '+').replaceAll('&#x3D;', '='))
      if (match) return (found = match[1] ?? match[0])
    }
    return undefined
  }, { message: `an email to ${email} matching ${pattern}`, timeout: 30_000 }).toBeTruthy()
  return found!
}

export async function signIn(page: Page, email: string, secret = password) {
  await page.goto(url('/login'))
  await page.getByLabel('Email address').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(secret)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
}

/** Creates an account through the registration page and opens the emailed verification link. */
export async function register(page: Page, fullName: string, email: string) {
  await page.goto(url('/register'))
  await page.getByLabel('Full name').fill(fullName)
  await page.getByLabel('Email address').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByLabel('Confirm password').fill(password)
  await page.getByRole('checkbox').check()
  await page.getByRole('button', { name: /create account/i }).click()
  const link = await mailTo(email, /href="([^"]*\/verify-email[^"]*)"/)
  await page.goto(link)
  await expect(page.getByRole('link', { name: /sign in/i })).toBeVisible()
}

/** A bearer token for checks that the screens do not offer. */
export async function apiToken(request: APIRequestContext, email: string, secret = password) {
  const response = await request.post(url('/api/auth/login'), { data: { email, password: secret } })
  expect(response.status(), 'sign-in for an API check').toBe(200)
  return (await response.json() as { accessToken: string }).accessToken
}
