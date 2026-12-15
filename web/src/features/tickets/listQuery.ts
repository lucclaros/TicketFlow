import { priorities, statusNames, type Priority, type Status } from './ticket'

/**
 * What the ticket list shows. The page address holds it, so a view survives a reload, can be shared
 * and follows Back and Forward.
 */
export type ListQuery = {
  search: string
  status: Status | ''
  priority: Priority | ''
  categoryId: number | null
  assignment: Assignment
  resolved: Resolved | ''
  sort: Sort
  direction: Direction
  page: number
}

export const searchMaxLength = 100
export const pageSize = 20
const lastPage = 1_000_000
const largestId = 2_147_483_647

export const statuses = Object.keys(statusNames) as Status[]
export const assignments = ['All', 'Mine', 'Unassigned'] as const
export const sorts = ['Updated', 'Created', 'Priority', 'Number'] as const
export const directions = ['Desc', 'Asc'] as const
export const resolutionWindows = ['Last7Days'] as const
export type Resolved = (typeof resolutionWindows)[number]
export type Assignment = (typeof assignments)[number]
export type Sort = (typeof sorts)[number]
export type Direction = (typeof directions)[number]

function oneOf<T extends string, F>(value: string | null, allowed: readonly T[], fallback: F) {
  return allowed.find((option) => option === value) ?? fallback
}

function wholeNumber(value: string | null, max: number) {
  const number = Number(value)
  return Number.isInteger(number) && number >= 1 && number <= max ? number : null
}

/** Mine is a queue of support staff. Unassigned also narrows a requester's own tickets. */
function parseAssignment(value: string | null, staff: boolean): Assignment {
  const assignment = oneOf(value, assignments, 'All' as const)
  return staff || assignment !== 'Mine' ? assignment : 'All'
}

/** Values the API would refuse, as in a mistyped link, are ignored. */
export function parseListQuery(params: URLSearchParams, staff: boolean): ListQuery {
  return {
    search: (params.get('search') ?? '').replaceAll('\0', '').trim().slice(0, searchMaxLength),
    status: oneOf(params.get('status'), statuses, '' as const),
    priority: oneOf(params.get('priority'), priorities, '' as const),
    categoryId: wholeNumber(params.get('categoryId'), largestId),
    assignment: parseAssignment(params.get('assignment'), staff),
    resolved: oneOf(params.get('resolved'), resolutionWindows, '' as const),
    sort: oneOf(params.get('sort'), sorts, 'Updated' as const),
    direction: oneOf(params.get('direction'), directions, 'Desc' as const),
    page: wholeNumber(params.get('page'), lastPage) ?? 1,
  }
}

/** Only what differs from the default view, so that plain addresses stay plain. */
export function toParams(query: ListQuery) {
  const params = new URLSearchParams()
  if (query.search) params.set('search', query.search)
  if (query.status) params.set('status', query.status)
  if (query.priority) params.set('priority', query.priority)
  if (query.categoryId) params.set('categoryId', String(query.categoryId))
  if (query.assignment !== 'All') params.set('assignment', query.assignment)
  if (query.resolved) params.set('resolved', query.resolved)
  if (query.sort !== 'Updated') params.set('sort', query.sort)
  if (query.direction !== 'Desc') params.set('direction', query.direction)
  if (query.page > 1) params.set('page', String(query.page))
  return params
}

export function listPath(query: ListQuery) {
  const search = toParams(query).toString()
  return search ? `/tickets?${search}` : '/tickets'
}

export function apiPath(query: ListQuery) {
  const params = toParams(query)
  params.set('page', String(query.page))
  params.set('pageSize', String(pageSize))
  return `/api/tickets?${params}`
}

/** For support staff the assignment is the view being looked at, not one more filter. */
export const isFiltered = (query: ListQuery, staff: boolean) =>
  !!(query.search || query.status || query.priority || query.categoryId || query.resolved) ||
  (!staff && query.assignment !== 'All')

export const withoutFilters = (query: ListQuery, staff: boolean): ListQuery => ({
  ...query,
  search: '',
  status: '',
  priority: '',
  categoryId: null,
  resolved: '',
  assignment: staff ? query.assignment : 'All',
  page: 1,
})
