import { expect, test, type Page } from '@playwright/test'
import { password } from '../scripts/environment.mjs'

const output = new URL('../../docs/screenshots/', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')
const agent = { email: 'sam.agent@example.com', name: 'Sam Agent' }

async function signIn(page: Page) {
  await page.goto('/sign-in')
  await page.getByLabel('Email').fill(agent.email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText(`Welcome, ${agent.name}.`, { exact: false })).toBeVisible()
}

async function settle(page: Page) {
  await page.evaluate(() => document.fonts.ready)
  await page.mouse.move(0, 0)
}

const desktop = { width: 1280, height: 800 }
const phone = { width: 390, height: 844 }

for (const scheme of ['light', 'dark'] as const) {
  test.describe(scheme, () => {
    test.use({ colorScheme: scheme, viewport: desktop })

    test('dashboard and queue', async ({ page }) => {
      await signIn(page)
      await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible()
      await expect(page.getByRole('link', { name: /Unassigned/ }).first()).toBeVisible()
      await settle(page)
      await page.screenshot({ path: `${output}dashboard-${scheme}.png` })

      await page.goto('/tickets')
      await expect(page.getByRole('link', { name: 'Shared mailbox does not show new messages' })).toBeVisible()
      // Taller than the other pictures, so the filters do not hide the list.
      await page.setViewportSize({ width: 1280, height: 1250 })
      await settle(page)
      await page.screenshot({ path: `${output}queue-${scheme}.png` })
    })

    test('ticket detail', async ({ page }) => {
      await signIn(page)
      await page.goto('/tickets')
      await page.getByRole('link', { name: 'Shared mailbox does not show new messages' }).click()
      await expect(page.getByRole('heading', { name: 'Shared mailbox does not show new messages' })).toBeVisible()
      await expect(page.locator('blockquote').first()).toBeVisible()
      await settle(page)
      await page.screenshot({ path: `${output}ticket-${scheme}.png`, fullPage: true })
    })
  })
}

test.describe('phone', () => {
  test.use({ colorScheme: 'dark', viewport: phone, deviceScaleFactor: 2, isMobile: true, hasTouch: true })

  test('queue and ticket', async ({ page }) => {
    await signIn(page)
    await page.goto('/tickets')
    await expect(page.getByRole('link', { name: 'Shared mailbox does not show new messages' })).toBeVisible()
    await settle(page)
    await page.screenshot({ path: `${output}queue-mobile-dark.png` })

    await page.getByRole('link', { name: 'Shared mailbox does not show new messages' }).click()
    await expect(page.locator('blockquote').first()).toBeVisible()
    await settle(page)
    await page.screenshot({ path: `${output}ticket-mobile-dark.png`, fullPage: true })
  })
})
