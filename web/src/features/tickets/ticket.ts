export const titleMaxLength = 150
export const descriptionMaxLength = 4000

export const priorities = ['Low', 'Medium', 'High', 'Urgent'] as const
export type Priority = (typeof priorities)[number]
export type Status = 'Open' | 'InProgress' | 'WaitingForRequester' | 'Resolved' | 'Closed'

export type Category = { id: number; name: string }

export type TicketSummary = {
  id: string
  number: number
  title: string
  status: Status
  priority: Priority
  categoryName: string
  requesterName: string
  assigneeName: string | null
  createdAt: string
  updatedAt: string
}

export type Ticket = Omit<TicketSummary, 'categoryName'> & {
  description: string
  category: Category
  assigneeId: string | null
  version: number
  actions: TicketActions
}

/** What the server says the signed-in user can do with the ticket as it is now. */
export type TicketActions = {
  take: boolean
  assign: boolean
  unassign: boolean
  classify: boolean
  comment: boolean
  transitions: Transition[]
}

export type Transition = { status: Status; requiresComment: boolean }

export const commentMaxLength = 4000

export const statusNames: Record<Status, string> = {
  Open: 'Open',
  InProgress: 'In progress',
  WaitingForRequester: 'Waiting for requester',
  Resolved: 'Resolved',
  Closed: 'Closed',
}

export type Agent = { id: string; displayName: string }

export type DashboardSummary = {
  open: number
  unassigned: number
  inProgress: number
  resolvedLast7Days: number
  openByPriority: { priority: Priority; count: number }[]
}

export type TicketPage = {
  items: TicketSummary[]
  page: number
  pageSize: number
  totalCount: number
}

export type HistoryEntry = {
  id: string
  eventType: 'Created' | 'AssigneeChanged' | 'CategoryChanged' | 'PriorityChanged' | 'StatusChanged'
  actorName: string
  oldValue: string | null
  newValue: string | null
  commentId: string | null
  comment: string | null
  occurredAt: string
  /** The AI run that suggested the change. For support staff only. */
  aiRunId?: string
}

export type TicketComment = {
  id: string
  authorName: string
  byRequester: boolean
  body: string
  createdAt: string
}

export const noteMaxLength = 4000

/** What support staff write for each other. Requesters never get one. */
export type InternalNote = {
  id: string
  /** Null for a note that TicketFlow wrote, about something that happened on GitHub. */
  authorName: string | null
  body: string
  createdAt: string
  /** The AI run that wrote it: the author approved it. */
  aiRunId?: string
}

export type CommentCreated = { comment: TicketComment; ticket: Ticket }
