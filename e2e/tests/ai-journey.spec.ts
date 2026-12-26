import { execFile } from 'node:child_process'
import { promisify } from 'node:util'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { newSuffix, openTicket, register, signIn } from './people'

const admin = { email: 'morgan.admin@example.com', name: 'Morgan Admin' }
const agent = { email: 'sam.agent@example.com', name: 'Sam Agent' }

/** What a write needs besides the session cookie. */
async function writing(request: APIRequestContext) {
  const { token } = await (await request.get('/api/auth/antiforgery')).json()
  return { 'X-XSRF-TOKEN': token as string }
}

/** A ticket's priority badge, whose text starts with its bars. */
const badge = (priority: string) => new RegExp(`^[▂▄▆█]+\\s*${priority} priority$`)

/** What a person's MCP client reads with their token, through the real MCP server. */
async function readWithMcp(token: string, text: string) {
  const { stdout } = await promisify(execFile)('uv', ['run', '--locked', 'python', '-m', 'tests.e2e_mcp', text], {
    cwd: '../ai-service',
    env: { ...process.env, TICKETFLOW_MCP_TOKEN: token, TICKETFLOW_MCP_API_URL: 'http://localhost:5080' },
  })
  return JSON.parse(stdout)
}

const region = (page: Page, name: string) => page.getByRole('region', { name, exact: true })

// The models are simulated (ai-service/tests/e2e_server.py): this checks that the parts work together,
// and says nothing about how good a model is.
test('the AI answers, analyzes and proposes, and a person decides (simulated models)', async ({ browser }) => {
  const suffix = newSuffix()
  const requester = { email: `e2e-${suffix}@example.com`, name: `Riley ${suffix}` }
  const title = `Tunnel ${suffix} drops every hour`
  const twin = `Again: tunnel ${suffix} drops every hour`
  const article = `Article about tunnel ${suffix}`

  const [requesterPage, adminPage, agentPage] = await Promise.all(
    [1, 2, 3].map(async () => (await browser.newContext()).newPage()),
  )
  const solution = `How to keep tunnel ${suffix} up`
  let documentPath = ''
  let solutionPath = ''

  try {
    await test.step('an administrator adds an article, and the worker indexes it', async () => {
      await signIn(adminPage, admin)
      await adminPage.getByRole('link', { name: 'Knowledge base' }).click()
      await adminPage.getByRole('link', { name: 'Documents' }).click()
      await adminPage.getByLabel('File').setInputFiles({
        name: `${suffix}.md`,
        mimeType: 'text/markdown',
        buffer: Buffer.from(`# Tunnel ${suffix}\n\nWhen tunnel ${suffix} drops every hour, renew its lease.\n`),
      })
      await adminPage.getByLabel('Title (optional)').fill(article)
      await adminPage.getByRole('button', { name: 'Add document' }).click()
      await adminPage.getByRole('link', { name: article }).click()
      await expect(adminPage.getByRole('heading', { name: article })).toBeVisible()
      documentPath = `/api/kb/documents/${new URL(adminPage.url()).pathname.split('/').pop()}`
      // The page follows the worker by itself.
      await expect(adminPage.getByText('Indexing: done')).toBeVisible({ timeout: 30_000 })
      await expect(adminPage.getByText('✓Ready', { exact: true })).toBeVisible()
      await expect(adminPage.getByText('1 passage. The AI searches these, not the whole file.')).toBeVisible()
    })

    const ticketPath = await test.step('a requester opens two tickets about the same thing', async () => {
      await register(requesterPage, requester)
      await openTicket(requesterPage, {
        title: twin,
        category: 'Network',
        priority: 'Low',
        description: `Tunnel ${suffix} drops and I have to sign in again.`,
      })
      return await openTicket(requesterPage, {
        title,
        category: 'Software',
        priority: 'Low',
        description: `Tunnel ${suffix} drops and I have to sign in again.`,
      })
    })

    await test.step('an agent asks the knowledge base, and gets the source', async () => {
      await signIn(agentPage, agent)
      await agentPage.getByRole('link', { name: 'Knowledge base' }).click()
      await agentPage.getByLabel('Question').fill(`Why does tunnel ${suffix} drop every hour?`)
      await agentPage.getByRole('button', { name: 'Ask', exact: true }).click()
      const answer = region(agentPage, 'Answer')
      await expect(answer.getByText('Simulated answer.')).toBeVisible({ timeout: 30_000 })
      await answer.getByText(article).click()
      await expect(answer.getByText('renew its lease')).toBeVisible()
    })

    await test.step('the ticket shows the similar one', async () => {
      await agentPage.goto(ticketPath)
      const similar = region(agentPage, 'Similar tickets').getByRole('listitem')
      await expect(similar.first()).toContainText(twin)
    })

    await test.step('the Copilot analyzes the ticket, with the same source and the similar ticket', async () => {
      const copilot = region(agentPage, 'AI Copilot')
      await copilot.getByRole('button', { name: 'Analyze ticket' }).click()
      await expect(copilot.getByText('Simulated summary.')).toBeVisible({ timeout: 30_000 })
      await expect(copilot.getByText('Simulated step.')).toContainText('[1]')
      await expect(copilot.getByText(article)).toBeVisible()
      await expect(copilot.getByText(/only staff may see and tickets of other people/)).toBeVisible()
      await copilot.getByText('How it was made').click()
      await expect(copilot.getByText(/^Found similar tickets: #\d+/)).toBeVisible()
    })

    await test.step('the agent proposes, and nothing changes until a person approves', async () => {
      const panel = region(agentPage, 'AI agent')
      await panel.getByRole('button', { name: 'Ask the agent' }).click()
      const approve = panel.getByRole('button', { name: 'Approve: Classify it as Network, High priority' })
      await expect(approve).toBeVisible({ timeout: 30_000 })
      await expect(panel.getByText('Simulated words of the agent.')).toBeVisible()
      await requesterPage.reload()
      await expect(requesterPage.getByText(badge('Low'))).toBeVisible()

      await approve.click()
      await expect(panel.getByText('Approved and done: Classify it as Network, High priority.')).toBeVisible()
      await panel.getByRole('button', { name: 'Approve: Add an internal note' }).click()
      await expect(panel.getByText('Approved and done: Add an internal note.')).toBeVisible()
      await expect(panel.getByText(`Approved by ${agent.name}`)).toHaveCount(2)
    })

    await test.step('an approved GitHub issue in demo mode is kept, and never looks real', async () => {
      const panel = region(agentPage, 'AI agent')
      const name = 'Create a GitHub issue in example/ticketflow-e2e (demo: nothing is sent)'
      const proposal = panel.getByRole('listitem').filter({ hasText: name })
      await expect(proposal).toContainText('Ask [email] or (at)octocat.')
      await expect(region(agentPage, 'GitHub issue')).toHaveCount(0)
      // Sam does not have the ticket.
      await proposal.getByRole('button', { name: `Approve: ${name}` }).click()
      await expect(panel.getByRole('alert')).toContainText('Only the assigned agent or an administrator')
      await adminPage.goto(ticketPath)
      await region(adminPage, 'AI agent').getByRole('button', { name: `Approve: ${name}` }).click()

      const issue = region(adminPage, 'GitHub issue')
      await expect(issue.getByText('Demo: nothing was sent to GitHub, and this issue does not exist.')).toBeVisible()
      await expect(issue.getByText(`Simulated issue: ${title}`)).toBeVisible()
      await expect(issue.getByRole('link')).toHaveCount(0)
      await adminPage.goto(documentPath.replace('/api/kb/documents', '/knowledge/documents'))
    })

    await test.step('the ticket and its history show what was approved, and that the AI proposed it', async () => {
      const timeline = region(agentPage, 'Timeline')
      await expect(agentPage.getByText(badge('High'))).toBeVisible()
      await expect(timeline.getByText('from Software to Network, as the AI agent proposed')).toBeVisible()
      await expect(timeline.getByText('from Low to High, as the AI agent proposed')).toBeVisible()
      const note = timeline.getByRole('listitem').filter({ hasText: 'Simulated note.' })
      await expect(note).toContainText(`${agent.name} approved this note, written by the AI agent`)
    })

    await test.step('the requester sees the change, and nothing of the AI', async () => {
      const calls: string[] = []
      requesterPage.on('request', (request) => calls.push(new URL(request.url()).pathname))
      await requesterPage.reload()
      const timeline = region(requesterPage, 'Timeline')
      await expect(timeline.getByText('from Low to High')).toBeVisible()
      await expect(requesterPage.getByText(/\bAI\b|Simulated/)).toHaveCount(0)
      // Not the development server's own files, which have an `ai` folder too.
      const api = calls.filter((path) => path.startsWith('/api/'))
      expect(api.length).toBeGreaterThan(0)
      expect(api.filter((path) => path.includes('/ai/'))).toEqual([])
    })

    await test.step('the runs and their numbers say that the models were simulated', async () => {
      await agentPage.getByRole('link', { name: 'AI runs' }).click()
      await expect(agentPage.getByText(/^Includes [\d,]+ simulated runs?,/)).toBeVisible()
      await expect(agentPage.getByRole('row', { name: /^fake-e2e \(fake\)/ })).toBeVisible()
      const run = agentPage.getByRole('listitem').filter({ hasText: /^Agent · Finished/ }).first()
      await run.locator('summary').click()
      await expect(run.getByText('Classify it as Network, High priority: approved')).toBeVisible()
      await expect(run.getByText('fake-e2e chose: search_knowledge_base.')).toBeVisible()
    })

    await test.step('an MCP client reads TicketFlow as the agent, until the token is revoked', async () => {
      await agentPage.getByRole('button', { name: /Account:/ }).click()
      await agentPage.getByRole('link', { name: 'Access tokens' }).click()
      await agentPage.getByLabel('Name').fill(`Client ${suffix}`)
      await agentPage.getByRole('button', { name: 'Create token' }).click()
      const token = await agentPage.getByLabel('Your new token').inputValue()

      const read = await readWithMcp(token, title)
      expect(read.get_ticket).toMatchObject({ title, status: 'Open', priority: 'High' })
      expect(JSON.stringify(read)).not.toContain(requester.name)
      expect(JSON.stringify(read)).not.toContain('Simulated note.')
      expect(read.find_similar_tickets.items[0].title).toBe(twin)
      expect(read.search_knowledge_base.passages[0].documentTitle).toBe(article)
      expect(read.list_ticket_options.categories).toContainEqual({ id: expect.any(Number), name: 'Network' })

      await agentPage.getByRole('button', { name: `Revoke Client ${suffix}…` }).click()
      await agentPage.getByRole('button', { name: 'Confirm: revoke' }).click()
      await expect(agentPage.getByText(`Revoked: Client ${suffix}.`)).toBeVisible()
      expect((await readWithMcp(token, title)).error).toContain('refused the access token')
    })

    await test.step('an approved escalation in demo mode keeps its message, and never looks sent', async () => {
      const outage = await openTicket(requesterPage, {
        title: `Outage ${suffix}`,
        category: 'Software',
        priority: 'Low',
        description: `Nobody can work at site ${suffix}.`,
      })
      await agentPage.goto(outage)
      const panel = region(agentPage, 'AI agent')
      await panel.getByRole('button', { name: 'Ask the agent' }).click()
      const name = 'Escalate it: Urgent priority, and an internal note with the reason'
      const approve = panel.getByRole('button', { name: `Approve: ${name}` })
      await expect(approve).toBeVisible({ timeout: 30_000 })
      await expect(panel.getByText('Demo mode: approving it keeps the message for Slack. Nothing is sent.')).toBeVisible()
      await approve.click()
      await expect(panel.getByText(`Approved and done: ${name}.`)).toBeVisible()

      const notification = region(agentPage, 'Escalation notification')
      await expect(notification.getByText('Demo: nothing was sent to Slack, and nobody was told.')).toBeVisible()
      await expect(notification.getByText(/^Ticket \d+ was escalated in TicketFlow: its priority is now Urgent\.$/)).toBeVisible()
      await expect(notification.getByText(/Simulated|Outage|Riley/)).toHaveCount(0)
      await expect(agentPage.getByText(badge('Urgent'))).toBeVisible()
    })

    await test.step('the agent resolves the ticket, and publishes it without personal data', async () => {
      await agentPage.goto(ticketPath)
      await agentPage.getByRole('button', { name: 'Take ticket' }).click()
      await agentPage.getByRole('button', { name: 'Start progress' }).click()
      await agentPage.getByRole('button', { name: 'Resolve' }).click()
      await agentPage
        .getByLabel('Resolution comment')
        .fill(`Renewed the lease for ${requester.name}, ${requester.email}. The password is Secret-${suffix}-1.`)
      await agentPage.getByRole('button', { name: 'Confirm: resolve' }).click()

      const section = region(agentPage, 'Knowledge base article')
      await section.getByRole('button', { name: 'Prepare an article' }).click()
      const text = section.getByLabel('Article text')
      await expect(text).toHaveValue(/Renewed the lease for \[requester\], \[email\]\. The password is \[password\]\./)

      // What a person writes back is refused, and nothing is stored.
      await section.getByLabel('Article title').fill(solution)
      await text.fill(`Tunnel ${suffix}: ask ${requester.email}.`)
      await section.getByRole('button', { name: 'Publish for support staff' }).click()
      await expect(section.getByRole('alert')).toContainText(`email address: ${requester.email}`)

      await text.fill(`When tunnel ${suffix} drops, renew the lease of [requester].`)
      await section.getByRole('button', { name: 'Publish for support staff' }).click()
      await expect(section.getByText('Article published.')).toBeVisible()
      await section.getByRole('link', { name: solution }).click()
      solutionPath = `/api/kb/documents/${new URL(agentPage.url()).pathname.split('/').pop()}`
      await expect(agentPage.getByText('Indexing: done')).toBeVisible({ timeout: 30_000 })
      await expect(agentPage.getByText('Who can read it: Support staff only')).toBeVisible()
      await agentPage.getByRole('link', { name: /^ticket #\d+$/ }).click()
      await expect(agentPage).toHaveURL(new RegExp(`${ticketPath}$`))

      await requesterPage.reload()
      await expect(requesterPage.getByRole('heading', { name: 'Timeline' })).toBeVisible()
      await expect(requesterPage.getByText('Knowledge base article')).toHaveCount(0)
    })

    await test.step('the administrator deletes the article', async () => {
      await adminPage.getByRole('button', { name: 'Delete…' }).click()
      await adminPage.getByRole('button', { name: 'Confirm: delete' }).click()
      await expect(adminPage.getByText(`Deleted: ${article}.`)).toBeVisible()
      documentPath = ''
    })
  } finally {
    // The published ticket always, and the article after a failure. The runs keep their own copy of the
    // passages, and nobody else needs these.
    for (const path of [documentPath, solutionPath].filter(Boolean)) {
      const removed = await adminPage.request.delete(path, { headers: await writing(adminPage.request) })
      expect(removed.status()).toBe(204)
    }
  }
})
