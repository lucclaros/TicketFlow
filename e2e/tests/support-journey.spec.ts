import { expect, test, type Page } from '@playwright/test'
import { password } from '../scripts/environment.mjs'
import { watchAuthentication } from './authLog'

const agent = { email: 'sam.agent@example.com', name: 'Sam Agent' }

async function signIn(page: Page, email: string, name: string) {
  await page.goto('/sign-in')
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  // The welcome line only exists once the server confirmed the session.
  await expect(page.getByText(`Welcome, ${name}.`, { exact: false })).toBeVisible()
}

async function comment(page: Page, text: string) {
  await page.getByLabel('New comment').fill(text)
  await page.getByRole('button', { name: 'Post comment' }).click()
  await expect(page.locator('blockquote', { hasText: text })).toHaveCount(1)
}

test('a ticket goes from a new request to a resolved one', async ({ browser }, testInfo) => {
  // Everything this journey creates carries a unique suffix, so runs never meet each other's data.
  const suffix = `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}`
  const requester = { email: `e2e-${suffix}@example.com`, name: `Riley ${suffix}` }
  const title = `E2E: VPN drops every hour ${suffix}`

  const requesterContext = await browser.newContext()
  const agentContext = await browser.newContext()
  const logs = [watchAuthentication(requesterContext, 'requester'), watchAuthentication(agentContext, 'agent')]
  const requesterPage = await requesterContext.newPage()
  const agentPage = await agentContext.newPage()

  try {
    await test.step('the requester registers and signs in', async () => {
      await requesterPage.goto('/register')
      await requesterPage.getByLabel('Name').fill(requester.name)
      await requesterPage.getByLabel('Email').fill(requester.email)
      await requesterPage.getByLabel('Password', { exact: true }).fill(password)
      await requesterPage.getByRole('button', { name: 'Create account' }).click()
      await expect(requesterPage.getByRole('heading', { name: 'Sign in' })).toBeVisible()
      await requesterPage.getByLabel('Password', { exact: true }).fill(password)
      await requesterPage.getByRole('button', { name: 'Sign in' }).click()
      await expect(requesterPage.getByText(`Welcome, ${requester.name}.`, { exact: false })).toBeVisible()
    })

    let ticketPath = ''
    await test.step('the requester opens a ticket', async () => {
      await requesterPage.goto('/tickets/new')
      await requesterPage.getByLabel('Title').fill(title)
      await requesterPage.getByLabel('Category').selectOption({ label: 'Network' })
      await requesterPage.getByLabel('Priority').selectOption({ label: 'High' })
      await requesterPage.getByLabel('Description').fill('The connection drops and I have to sign in again.')
      await requesterPage.getByRole('button', { name: 'Create ticket' }).click()
      await expect(requesterPage.getByRole('heading', { name: title })).toBeVisible()
      await expect(requesterPage).toHaveURL(/\/tickets\/[0-9a-f-]{36}$/)
      ticketPath = new URL(requesterPage.url()).pathname
    })

    await test.step('an agent takes it and asks for information', async () => {
      await signIn(agentPage, agent.email, agent.name)
      await agentPage.goto(ticketPath)
      await agentPage.getByRole('button', { name: 'Take ticket' }).click()
      await expect(agentPage.getByText(`assigned the ticket to ${agent.name}`)).toBeVisible()
      await agentPage.getByRole('button', { name: 'Start progress' }).click()
      await expect(agentPage.getByText('from Open to In progress')).toBeVisible()
      await comment(agentPage, 'Which VPN client version do you use?')
      await agentPage.getByRole('button', { name: 'Wait for requester' }).click()
      await expect(agentPage.getByText('from In progress to Waiting for requester')).toBeVisible()
    })

    await test.step('the requester answers, which resumes the work', async () => {
      await requesterPage.goto(ticketPath)
      await expect(requesterPage.locator('blockquote', { hasText: 'Which VPN client version' })).toHaveCount(1)
      await comment(requesterPage, 'Version 5.1, on Windows 11.')
      await expect(requesterPage.getByText('from Waiting for requester to In progress')).toBeVisible()
    })

    await test.step('the agent resolves it', async () => {
      await agentPage.goto(ticketPath)
      await expect(agentPage.locator('blockquote', { hasText: 'Version 5.1' })).toHaveCount(1)
      await agentPage.getByRole('button', { name: 'Resolve' }).click()
      await agentPage.getByLabel('Resolution comment').fill('Updated the client to 5.2. The drops are gone.')
      await agentPage.getByRole('button', { name: 'Confirm: resolve' }).click()
      await expect(agentPage.getByText('from In progress to Resolved')).toBeVisible()
    })

    await test.step('the requester sees the resolution and signs out', async () => {
      await requesterPage.goto(ticketPath)
      await expect(requesterPage.getByText('from In progress to Resolved')).toBeVisible()
      await requesterPage.getByRole('button', { name: /Account:/ }).click()
      await requesterPage.getByRole('button', { name: 'Sign out' }).click()
      await expect(requesterPage.getByRole('heading', { name: 'Sign in' })).toBeVisible()
      // The session really ended: a private page sends the visitor back to sign in.
      await requesterPage.goto(ticketPath)
      await expect(requesterPage.getByRole('heading', { name: 'Sign in' })).toBeVisible()
    })
  } catch (error) {
    // Keep what the browser saw on the authentication endpoints (no bodies, no credentials).
    await Promise.all(logs.map((log) => log.attach(testInfo)))
    throw error
  }
})
