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
  type Direction,
  type ListQuery,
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

type Props = {
  query: ListQuery
  onApply: (query: ListQuery) => void
  /** When the tickets did not load either, that message and its retry are enough. */
  listFailed: boolean
}

/**
 * Search, filters and order. They are applied together with a button, so that moving through a list
 * with the arrow keys does not search, or add a history entry, at every step.
 */
export function TicketFilters({ query, onApply, listFailed }: Props) {
  const categories = useResource<Category[]>('/api/categories')
  const [draft, setDraft] = useState(query)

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
    // A different set of results starts at its first page.
    onApply({ ...draft, search: draft.search.trim(), page: 1 })
  }

  const unknownCategory =
    draft.categoryId !== null &&
    !categories.data?.some((category) => category.id === draft.categoryId)

  return (
    <form
      role="search"
      aria-label="Tickets"
      noValidate
      onSubmit={submit}
      className="card space-y-3"
    >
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
      <div className="grid gap-3 sm:grid-cols-2 md:grid-cols-3">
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
        {isFiltered(query) && (
          <Link
            className="text-accent text-sm underline"
            to={listPath({
              ...query,
              search: '',
              status: '',
              priority: '',
              categoryId: null,
              page: 1,
            })}
          >
            Clear filters
          </Link>
        )}
      </div>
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
