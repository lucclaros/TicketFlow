import type { Priority, Status } from '../tickets/ticket'
import { statusNames } from '../tickets/ticket'
import type { Run, RunSource, RunStep, RunUsage } from './run'

type Payloads = {
  Classify: { category: string; priority: Priority }
  Assign: { assigneeName: string }
  Status: { status: Status; comment?: string }
  InternalNote: { body: string }
  Escalate: { reason: string }
}

type OfKind = { [K in keyof Payloads]: { kind: K; payload: Payloads[K] } }[keyof Payloads]

/** Something the agent proposes to do. The server says whether it can still be decided. */
export type Proposal = OfKind & {
  id: string
  /** Why, in the model's words. */
  rationale: string
  status: 'Pending' | 'Executed' | 'Rejected' | 'Stale' | 'Expired'
  decidedByName: string | null
  decidedAt: string | null
}

/** Which limit ended the agent's work, when one did. */
export type Limit = 'model_calls' | 'tool_calls' | 'failed_calls' | 'tokens' | 'time' | 'context'

export type TriageRun = Run & {
  requestedByName: string
  createdAt: string
  result: {
    /** Null when a limit stopped the agent. */
    summary: string | null
    stopped: Limit | null
    readStaffDocuments: boolean
    readOtherTickets?: boolean
    sources: RunSource[]
  } | null
  steps: RunStep[]
  usage: RunUsage
  proposals: Proposal[]
}

export const limitNames: Record<Limit, string> = {
  model_calls: 'it asked the model too many times',
  tool_calls: 'it used too many tools',
  failed_calls: 'the model made too many mistakes',
  tokens: 'it used too much text',
  time: 'it ran out of time',
  context: 'the text no longer fit the model',
}

/** What approving a proposal does, in a few words. */
export function titleOf(proposal: Proposal) {
  switch (proposal.kind) {
    case 'Classify':
      return `Classify it as ${proposal.payload.category}, ${proposal.payload.priority} priority`
    case 'Assign':
      return `Assign it to ${proposal.payload.assigneeName}`
    case 'Status':
      return `Change the status to ${statusNames[proposal.payload.status]}`
    case 'InternalNote':
      return 'Add an internal note'
    case 'Escalate':
      return 'Escalate it: Urgent priority, and an internal note with the reason'
  }
}
