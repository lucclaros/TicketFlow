import type { Priority } from '../tickets/ticket'
import type { Run, RunSource, RunStatus } from './run'

export type RunSummary = { id: string; kind: 'Analyze' | 'Answer'; status: RunStatus }

/** What the model suggests about a ticket. Analyses made before T-019 only have the summary. */
export type Analysis = {
  summary: string
  intent?: string
  category?: string
  priority?: Priority
  missingInformation?: string[]
  escalation?: { needed: boolean; reason: string | null }
  resolutionSteps?: { text: string; citations: string[] }[]
  /** Null when it was left out, because it asked for a password or a code. */
  draftReply?: string | null
  readStaffDocuments?: boolean
  sources?: RunSource[]
}

export type AnalysisRun = Run & {
  requestedByName: string
  createdAt: string
  result: Analysis | null
  steps: { ordinal: number; summary: string }[]
}

/** A category and a priority to fill the classification form with. */
export type Classification = { category: string; priority: Priority }

/** Something taken from an analysis into a form. The ID tells one use from the next. */
export type Taken<T> = { id: number; value: T }
