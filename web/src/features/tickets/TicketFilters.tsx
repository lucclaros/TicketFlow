import { useState, type FormEvent, type ReactNode } from 'react'
import { Link } from 'react-router'
import { Field } from '../../components/Field'
import { LoadError } from '../../components/LoadState'
import { useResource } from '../../lib/useResource'
import {
  isFiltered,
  listPath,
  searchMaxLength,
  statuses,
  toParams,
  withoutFilters,
  type Direction,
  type ListQuery,
  type Resolved,
  type Sort,
} from './listQuery'
import { priorities, statusNames, type Category, type Priority, type Status } from './ticket'

const sortNames: Record<Sort, string> = {
  Updated: 'Last updated',
  Created: 'Creation date',
  Priority: 'Priority',
  Number: 'Number',
}

const directionNames: Record<Direction, string> = { Desc: 'Descending', Asc: 'Ascending' }

const resolvedName = 'Resolved in the last 7 days'

/** The filters and the order in words, so they can be read while their controls are folded away. */
function describe(query: ListQuery, staff: boolean, categories: Category[] | undefined) {
  const category = categories?.find((candidate) => candidate.id === query.categoryId)
  return [
    query.status && `Status: ${statusNames[query.status]}`,
    query.priority && `Priority: ${query.priority}`,
    query.categoryId && `Category: ${category?.name ?? 'selected category'}`,
    !staff && query.assignment === 'Unassigned' && 'Unassigned',
    query.resolved && resolvedName,
    (query.sort !== 'Updated' || query.direction !== 'Desc') &&
      `Order: ${sortNames[query.sort].toLowerCase()}, ${directionNames[query.direction].toLowerCase()}`,
  ].filter((label) => typeof label === 'string' && label !== '') as string[]
}

type Props = {
  query: ListQuery
  staff: boolean
  onApply: (query: ListQuery) => void
  /** When the tickets did not load either, that message and its retry are enough. */
  listFailed: boolean
}

/**
 * Search, filters and order. They are applied together with a button, so that moving through a list
 * with the arrow keys does not search, or add a history entry, at every step.
 */
export function TicketFilters({ query, staff, onApply, listFailed }: Props) {
  const categories = useResource<Category[]>('/api/categories')
  const [draft, setDraft] = useState(query)
  // Only matters on narrow screens, where the controls are folded to show the results sooner.
  const [open, setOpen] = useState(false)

  // When the address changes, as with Back, the controls show what the list shows. Adjusting the
  // state here, instead of remounting the form, keeps the focus where it is.
  const applied = toParams(query).toString()
  const [shown, setShown] = useState(applied)
  if (shown !== applied) {
    setShown(applied)
    setDraft(query)
  }

  const change = (changes: Partial<ListQuery>) => setDraft((current) => ({ ...current, ...changes }))

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    setOpen(false)
    // A different set of results starts at its first page.
    onApply({ ...draft, search: draft.search.trim(), page: 1 })
  }

  const unknownCategory =
    draft.categoryId !== null &&
    !categories.data?.some((category) => category.id === draft.categoryId)

  const chosen = describe(query, staff, categories.data)
  const labels = query.search ? [`Search: “${query.search}”`, ...chosen] : chosen

  return (
    <form
      role="search"
      aria-label="Tickets"
      noValidate
      onSubmit={submit}
      className="card space-y-3"
    >
      <div className="flex items-end gap-2">
        <div className="min-w-0 flex-1">
          <Field label="Search by number or title" name="search">
            {(control) => (
              <input
                {...control}
                type="search"
                autoComplete="off"
                maxLength={searchMaxLength}
                value={draft.search}
                onChange={(event) => change({ search: event.target.value })}
              />
            )}
          </Field>
        </div>
        <button
          type="button"
          className="button py-2.5 md:hidden"
          aria-expanded={open}
          aria-controls="ticket-filters"
          onClick={() => setOpen((current) => !current)}
        >
          {chosen.length > 0 ? `Filters (${chosen.length})` : 'Filters'}
        </button>
      </div>
      <div
        id="ticket-filters"
        className={`gap-3 sm:grid-cols-2 md:grid md:grid-cols-3 ${open ? 'grid' : 'hidden'}`}
      >
        <Select
          label="Status"
          name="status"
          value={draft.status}
          onChange={(value) => change({ status: value as Status | '' })}
        >
          <option value="">Any status</option>
          {statuses.map((status) => (
            <option key={status} value={status}>
              {statusNames[status]}
            </option>
          ))}
        </Select>
        <Select
          label="Priority"
          name="priority"
          value={draft.priority}
          onChange={(value) => change({ priority: value as Priority | '' })}
        >
          <option value="">Any priority</option>
          {priorities.map((priority) => (
            <option key={priority} value={priority}>
              {priority}
            </option>
          ))}
        </Select>
        <Select
          label="Category"
          name="categoryId"
          value={String(draft.categoryId ?? '')}
          onChange={(value) => change({ categoryId: value ? Number(value) : null })}
        >
          <option value="">Any category</option>
          {categories.data?.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
          {unknownCategory && <option value={draft.categoryId!}>Selected category</option>}
        </Select>
        <Select
          label="Resolution"
          name="resolved"
          value={draft.resolved}
          onChange={(value) => change({ resolved: value as Resolved | '' })}
        >
          <option value="">Any time</option>
          <option value="Last7Days">{resolvedName}</option>
        </Select>
        <Select
          label="Sort by"
          name="sort"
          value={draft.sort}
          onChange={(value) => change({ sort: value as Sort })}
        >
          {Object.entries(sortNames).map(([value, name]) => (
            <option key={value} value={value}>
              {name}
            </option>
          ))}
        </Select>
        <Select
          label="Order"
          name="direction"
          value={draft.direction}
          onChange={(value) => change({ direction: value as Direction })}
        >
          {Object.entries(directionNames).map(([value, name]) => (
            <option key={value} value={value}>
              {name}
            </option>
          ))}
        </Select>
      </div>
      {categories.error !== undefined && !listFailed && (
        <LoadError message="The categories could not be loaded." onRetry={categories.retry} />
      )}
      <div className="flex flex-wrap items-center gap-3">
        <button type="submit" className="button button-primary">
          Apply
        </button>
        {isFiltered(query, staff) && (
          <Link
            className="text-accent text-sm underline"
            to={listPath(withoutFilters(query, staff))}
          >
            Clear filters
          </Link>
        )}
      </div>
      {labels.length > 0 && (
        <ul aria-label="Applied filters" className="flex flex-wrap gap-2 text-xs">
          {labels.map((label) => (
            <li key={label} className="border-line rounded-full border px-2 py-0.5 break-all">
              {label}
            </li>
          ))}
        </ul>
      )}
    </form>
  )
}

function Select({
  label,
  name,
  value,
  onChange,
  children,
}: {
  label: string
  name: string
  value: string
  onChange: (value: string) => void
  children: ReactNode
}) {
  return (
    <Field label={label} name={name}>
      {(control) => (
        <select {...control} value={value} onChange={(event) => onChange(event.target.value)}>
          {children}
        </select>
      )}
    </Field>
  )
}
