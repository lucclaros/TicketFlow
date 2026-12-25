import { expect, test, type Page } from '@playwright/test'
import { watchAuthentication } from './authLog'
import { newSuffix, openTicket, register, signIn } from './people'

const agent = { email: 'sam.agent@example.com', name: 'Sam Agent' }

async function comment(page: Page, text: string) {
  await page.getByLabel('New comment').fill(text)
  await page.getByRole('button', { name: 'Post comment' }).click()
  await expect(page.locator('blockquote', { hasText: text })).toHaveCount(1)
}

test('a ticket goes from a new request to a resolved one', async ({ browser }, testInfo) => {
  const suffix = newSuffix()
  const requester = { email: `e2e-${suffix}@example.com`, name: `Riley ${suffix}` }
  const title = `E2E: VPN drops every hour ${suffix}`

  const requesterContext = await browser.newContext()
  const agentContext = await browser.newContext()
  const logs = [watchAuthentication(requesterContext, 'requester'), watchAuthentication(agentContext, 'agent')]
  const requesterPage = await requesterContext.newPage()
  const agentPage = await agentContext.newPage()

  try {
    await test.step('the requester registers and signs in', async () => {
      await register(requesterPage, requester)
    })

    let ticketPath = ''
    await test.step('the requester opens a ticket', async () => {
      ticketPath = await openTicket(requesterPage, {
        title,
        category: 'Network',
        priority: 'High',
        description: 'The connection drops and I have to sign in again.',
      })
    })

    await test.step('an agent takes it and asks for information', async () => {
      await signIn(agentPage, agent)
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
