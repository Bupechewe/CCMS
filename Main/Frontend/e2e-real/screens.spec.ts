// Every main screen, for each kind of person, at a phone width and at the width a 1280 px window has at 200% zoom.
// Each screen is scanned for accessibility problems and for sideways scrolling.
import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'
import { password, signIn, stack, url } from './helpers'
import { publishTerms, readyAdministrator, seed, type Sample } from './seed'

test.describe.configure({ mode: 'serial' })

const widths = [{ name: '360px', width: 360, height: 740 }, { name: '200%', width: 640, height: 512 }]
let sample: Sample

test.beforeAll(async () => {
  test.setTimeout(240_000)
  sample = await seed(`s${Date.now().toString(36)}`)
})

async function settled(page: Page) {
  await page.waitForLoadState('networkidle')
  await expect(page.locator('.ui-skeleton, [aria-busy="true"]')).toHaveCount(0)
  // Entrance animations change colours while they run.
  await page.evaluate(() => Promise.all(document.getAnimations()
    .filter((a) => a.effect?.getTiming().iterations !== Infinity).map((a) => a.finished.catch(() => {}))))
}

async function problems(page: Page, label: string): Promise<string[]> {
  await settled(page)
  const found = (await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice']).analyze())
    .violations.map((v) => `${label}: ${v.id} (${v.impact}) ${v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join(' | ')}`)
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  if (overflow > 0) found.push(`${label}: the page scrolls sideways by ${overflow}px`)
  return found
}

async function scan(page: Page, screens: string[]) {
  // The first visit of a development build can be slow while it is compiled.
  const found: string[] = []
  for (const size of widths) {
    await page.setViewportSize(size)
    for (const route of screens) {
      await page.goto(url(route))
      await expect(page.locator('h1').first()).toBeVisible()
      found.push(...await problems(page, `${size.name} ${route}`))
    }
  }
  expect(found.join('\n')).toBe('')
}

test('public screens', async ({ page }) => {
  test.setTimeout(300_000)
  const { slug, guest } = sample
  await scan(page, ['/', '/login', '/register', '/forgot-password', '/resend-verification', '/reset-password', '/recover',
    '/verify-email', '/accept-invitation', '/create-organization', '/submit-complaint', '/track', '/session-expired',
    '/server-error', '/legal/privacy', '/legal/terms', `/public/organizations/${slug}`, `/public/organizations/${slug}/terms`,
    `/public/complaints/${guest.reference}/track`])
})

test('owner screens', async ({ page }) => {
  test.setTimeout(300_000)
  await signIn(page, sample.people.owner)
  await expect(page).toHaveURL(/\/dashboard/)
  await scan(page, ['/dashboard', '/complaints', `/complaints/${sample.complaintId}`, '/my-complaints', '/notifications', '/account',
    '/organizations/new', '/analytics', '/reports', '/settings', '/settings/setup', '/settings/profile', '/settings/priorities',
    '/settings/configuration', '/settings/workflows', '/settings/legal', '/not-found', '/access-denied'])
})

test('handler screens', async ({ page }) => {
  test.setTimeout(240_000)
  await signIn(page, sample.people.handler)
  await expect(page).toHaveURL(/\/dashboard/)
  await scan(page, ['/dashboard', '/complaints', `/complaints/${sample.complaintId}`, '/work-history', '/notifications', '/account'])
})

test('complainant screens', async ({ page }) => {
  test.setTimeout(240_000)
  await signIn(page, sample.people.complainant)
  await expect(page).toHaveURL(/\/dashboard/)
  await scan(page, ['/dashboard', '/my-complaints', '/notifications', '/account', '/track'])
})

test('platform administrator screens', async ({ page }) => {
  test.setTimeout(240_000)
  // Run on its own, the starting password is still in place and the forced change screen can be checked too.
  const { adminEmail, adminPassword } = stack()
  await signIn(page, adminEmail, adminPassword)
  const change = page.getByRole('heading', { name: 'Change your password' })
  await expect(change.or(page.getByRole('alert'))).toBeVisible()
  if (await change.isVisible()) {
    await page.setViewportSize(widths[0])
    expect(await problems(page, '360px forced password')).toEqual([])
    await page.context().clearCookies()
    await page.evaluate(() => { localStorage.clear(); sessionStorage.clear() })
  }
  const admin = await readyAdministrator()
  await signIn(page, admin.email)
  await expect(page.getByText('CCMS platform administration')).toBeVisible()
  await scan(page, ['/admin/overview', '/admin/accounts', `/admin/accounts/${admin.userId}`, '/admin/organizations',
    `/admin/organizations/${sample.organizationId}`, '/admin/admins', '/admin/audit', '/admin/health', '/admin/account'])
})

test('open menus, a dialog and the submission receipt', async ({ page }) => {
  await page.setViewportSize(widths[0])
  await page.goto(url(`/public/organizations/${sample.slug}`))
  await page.getByRole('button', { name: 'Anonymous' }).click()
  await page.getByLabel('Subject').fill('Broken tap')
  await page.getByLabel('Description').fill('The public tap by the station is broken.')
  await page.getByRole('checkbox').check()
  await page.getByRole('button', { name: 'Submit complaint' }).click()
  await expect(page.getByRole('heading', { name: 'Complaint submitted' })).toBeVisible()
  const found = await problems(page, 'submission receipt')

  await signIn(page, sample.people.owner)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.getByRole('button', { name: 'Open navigation' }).click()
  found.push(...await problems(page, 'phone menu open'))
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: /account menu/i }).click()
  found.push(...await problems(page, 'account menu open'))
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page.getByRole('dialog')).toBeVisible()
  found.push(...await problems(page, 'confirmation dialog'))
  expect(found.join('\n')).toBe('')
})

// ---- Keyboard only ----

/** Presses Tab until the element has the focus, and fails if it cannot be reached. */
async function tabTo(page: Page, name: string | RegExp, role: 'button' | 'link' | 'textbox' | 'checkbox' | 'tab' = 'button') {
  const target = page.getByRole(role, { name, exact: typeof name === 'string' }).first()
  await expect(target).toBeVisible()
  for (let i = 0; i < 80; i++) {
    if (await target.evaluate((element) => element === document.activeElement)) return target
    await page.keyboard.press('Tab')
  }
  throw new Error(`Tab never reached ${role} ${name}`)
}

/** Something around the focused element shows where the keyboard is. */
async function expectVisibleFocus(page: Page) {
  const shown = await page.evaluate(() => {
    const style = getComputedStyle(document.activeElement!)
    return (style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) >= 2) || style.boxShadow !== 'none'
  })
  expect(shown, 'visible focus').toBeTruthy()
}

const focusIsInside = (page: Page, selector: string) =>
  page.evaluate((s) => document.activeElement === document.body || !!document.activeElement?.closest(s), selector)

test('keyboard: sign in, account menu, confirmation dialog and tabs', async ({ page }) => {
  await page.goto(url('/login'))
  await page.getByLabel('Email address').focus()
  await expectVisibleFocus(page)
  await page.keyboard.type(sample.people.owner)
  await page.keyboard.press('Tab')
  for (let i = 0; i < 3 && !await page.getByLabel('Password', { exact: true }).evaluate((e) => e === document.activeElement); i++)
    await page.keyboard.press('Tab')
  await page.keyboard.type(password)
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/dashboard/)

  // The skip link is first, and leads to the content.
  await page.reload()
  await settled(page)
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to main content' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.locator('#main-content')).toBeFocused()

  const trigger = page.getByRole('button', { name: /account menu/i })
  await trigger.focus()
  await expectVisibleFocus(page)
  await page.keyboard.press('Enter')
  await tabTo(page, 'Sign out')
  await expectVisibleFocus(page)
  await page.keyboard.press('Escape')
  await expect(trigger).toBeFocused()

  await page.keyboard.press('Enter')
  await tabTo(page, 'Sign out')
  await page.keyboard.press('Enter')
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused()
  for (let i = 0; i < 6; i++) {
    await page.keyboard.press(i < 3 ? 'Tab' : 'Shift+Tab')
    expect(await focusIsInside(page, 'dialog'), 'focus stays in the dialog').toBeTruthy()
  }
  await page.keyboard.press('Escape')
  await expect(dialog).toHaveCount(0)
  await expect(trigger).toBeFocused()

  await page.goto(url('/settings'))
  await settled(page)
  const tab = await tabTo(page, 'Priorities', 'link')
  await expectVisibleFocus(page)
  await expect(tab).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/settings\/priorities/)
})

test('keyboard: the phone menu keeps the focus, closes with Escape and gives the focus back', async ({ page }) => {
  await page.setViewportSize(widths[0])
  await signIn(page, sample.people.handler)
  await expect(page).toHaveURL(/\/dashboard/)
  await settled(page)
  const opener = page.getByRole('button', { name: 'Open navigation' })
  await opener.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('button', { name: 'Close menu' })).toBeFocused()
  await expectVisibleFocus(page)
  for (let i = 0; i < 15; i++) {
    await page.keyboard.press('Tab')
    // Nothing behind the open menu can be reached.
    expect(await focusIsInside(page, '#primary-navigation, [aria-label="Close navigation"]'), 'focus stays with the menu').toBeTruthy()
  }
  await page.keyboard.press('Escape')
  await expect(opener).toBeFocused()
  await expect(page.getByRole('navigation', { name: 'Main navigation' })).toBeHidden()
})

test('keyboard: the complaint page can be worked through in order', async ({ page }) => {
  await signIn(page, sample.people.handler)
  await expect(page).toHaveURL(/\/dashboard/)
  await page.goto(url(`/complaints/${sample.complaintId}`))
  await settled(page)
  const seen: string[] = []
  await page.locator('#main-content').focus()
  for (let i = 0; i < 60; i++) {
    await page.keyboard.press('Tab')
    const where = await page.evaluate(() => {
      const element = document.activeElement as HTMLElement
      if (element === document.body || !element.closest('#main-content')) return null
      const box = element.getBoundingClientRect()
      return `${element.tagName} ${Math.round(box.width)}x${Math.round(box.height)}`
    })
    if (!where) break
    seen.push(where)
    await expectVisibleFocus(page)
  }
  // It reaches the end instead of going round in circles, and never lands on something that cannot be seen.
  expect(seen.length).toBeGreaterThan(3)
  expect(seen.length).toBeLessThan(60)
  expect(seen.filter((entry) => entry.endsWith(' 0x0'))).toEqual([])
})

test('keyboard: the administrator area', async ({ page }) => {
  const admin = await readyAdministrator()
  await signIn(page, admin.email)
  await expect(page.getByText('CCMS platform administration')).toBeVisible()
  await settled(page)
  await tabTo(page, 'Organizations', 'link')
  await expectVisibleFocus(page)
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/admin\/organizations/)
  await page.goto(url(`/admin/organizations/${sample.organizationId}`))
  await settled(page)
  const suspend = await tabTo(page, /suspend/i)
  await page.keyboard.press('Enter')
  await expect(page.getByRole('dialog')).toBeVisible()
  await expect(page.getByLabel(/Reason/)).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(suspend).toBeFocused()
})

test('keyboard: the administrator drawer at 360 px opens, traps focus, closes with Escape and gives focus back', async ({ page }) => {
  const admin = await readyAdministrator()
  await page.setViewportSize(widths[0])
  await signIn(page, admin.email)
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
  await settled(page)
  const panel = page.locator('#admin-navigation')
  const open = page.getByRole('button', { name: 'Open navigation' })
  await expect(panel).toBeHidden()
  await open.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('button', { name: 'Close menu' })).toBeFocused()
  const found = await problems(page, '360px admin drawer open')
  for (let i = 0; i < 14; i++) {
    await page.keyboard.press('Tab')
    expect(await page.evaluate(() => document.activeElement?.closest('#admin-navigation') !== null)).toBe(true)
  }
  await page.keyboard.press('Escape')
  await expect(panel).toBeHidden()
  await expect(open).toBeFocused()
  expect(found).toEqual([])
})

test('the administrator area opens on the overview, and the desktop panel replaces the phone buttons', async ({ page }) => {
  const admin = await readyAdministrator()
  await page.setViewportSize({ width: 1280, height: 800 })
  await signIn(page, admin.email)
  await expect(page).toHaveURL(/\/admin\/overview$/)
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Open navigation' })).toBeHidden()
  await expect(page.getByRole('button', { name: 'Close menu' })).toBeHidden()
  await page.getByRole('navigation', { name: 'Administration sections' }).getByRole('link', { name: 'Accounts' }).click()
  await expect(page).toHaveURL(/\/admin\/accounts$/)
})

test('reduced motion removes the animations', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await signIn(page, sample.people.complainant)
  await expect(page).toHaveURL(/\/dashboard/)
  await settled(page)
  const moving = await page.evaluate(() => [...document.querySelectorAll('*')].filter((element) => {
    const style = getComputedStyle(element)
    const longest = (value: string) => Math.max(...value.split(',').map((part) => parseFloat(part) * (part.includes('ms') ? 1 : 1000)))
    return longest(style.transitionDuration) > 1 || (style.animationName !== 'none' && longest(style.animationDuration) > 1)
  }).map((element) => element.className.toString()))
  expect(moving).toEqual([])
})

// Last, because it changes the terms for everyone in the sample organization.
test('the terms dialog is accessible and cannot be escaped', async ({ page }) => {
  await publishTerms(sample.people.owner, sample.organizationId)
  await page.setViewportSize(widths[0])
  await signIn(page, sample.people.handler)
  const dialog = page.getByRole('dialog', { name: 'The terms have changed' })
  await expect(dialog.getByRole('checkbox')).toBeVisible()
  let found = await problems(page, '360px terms')
  await page.setViewportSize(widths[1])
  found = found.concat(await problems(page, '200% terms'))
  expect(found.join('\n')).toBe('')

  await page.keyboard.press('Escape')
  await page.keyboard.press('Escape')
  await expect(dialog).toBeVisible()
  for (let i = 0; i < 12; i++) {
    await page.keyboard.press('Tab')
    expect(await focusIsInside(page, 'dialog'), 'focus stays in the dialog').toBeTruthy()
  }
  const box = await tabTo(page, 'I have read and agree to these terms.', 'checkbox')
  await page.keyboard.press('Space')
  await expect(box).toBeChecked()
  await tabTo(page, 'Accept and continue')
  await expectVisibleFocus(page)
  await page.keyboard.press('Enter')
  await expect(page.getByRole('button', { name: /account menu/i })).toBeVisible()
})
