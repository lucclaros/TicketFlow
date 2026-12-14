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
  createdAt: string
}

export type Ticket = Omit<TicketSummary, 'categoryName'> & {
  description: string
  category: Category
  updatedAt: string
}

export type TicketPage = {
  items: TicketSummary[]
  page: number
  pageSize: number
  totalCount: number
}

export type HistoryEntry = {
  id: string
  eventType: 'Created'
  actorName: string
  occurredAt: string
}
