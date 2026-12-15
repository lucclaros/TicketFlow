import { defineConfig } from '@playwright/test'
import base from './playwright.config'

// Takes the pictures used in the README from the demo data. Not part of the regular test run.
export default defineConfig({
  ...base,
  testDir: 'screenshots',
  timeout: 120_000,
})
