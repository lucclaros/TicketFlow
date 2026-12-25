import { expect, type Page } from '@playwright/test'
import { password } from '../scripts/environment.mjs'

export type Someone = { email: string; name: string }

/** Everything a journey creates carries a unique suffix, so runs never meet each other's data. */
export const newSuffix = () => `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}`

export async function signIn(page: Page, { email, name }: Someone) {
  await page.goto('/sign-in')
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  // The welcome line only exists once the server confirmed the session.
  await expect(page.getByText(`Welcome, ${name}.`, { exact: false })).toBeVisible()
}

/** Creates a requester's account in the registration page, and signs in with it. */
export async function register(page: Page, { email, name }: Someone) {
  await page.goto('/register')
  await page.getByLabel('Name').fill(name)
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText(`Welcome, ${name}.`, { exact: false })).toBeVisible()
}

type NewTicket = { title: string; category: string; priority: string; description: string }

/** Opens a ticket as the requester signed in, and returns the path of its page. */
export async function openTicket(page: Page, ticket: NewTicket) {
  await page.goto('/tickets/new')
  await page.getByLabel('Title').fill(ticket.title)
  await page.getByLabel('Category').selectOption({ label: ticket.category })
  await page.getByLabel('Priority').selectOption({ label: ticket.priority })
  await page.getByLabel('Description').fill(ticket.description)
  await page.getByRole('button', { name: 'Create ticket' }).click()
  await expect(page.getByRole('heading', { name: ticket.title })).toBeVisible()
  await expect(page).toHaveURL(/\/tickets\/[0-9a-f-]{36}$/)
  return new URL(page.url()).pathname
}
