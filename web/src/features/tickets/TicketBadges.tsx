import { statusNames, type Priority, type Status } from './ticket'

const statusIcons: Record<Status, string> = {
  Open: '○',
  InProgress: '◐',
  WaitingForRequester: '◔',
  Resolved: '✓',
  Closed: '■',
}

// Bars grow with urgency, so priority does not depend on color.
const priorityBars: Record<Priority, string> = {
  Low: '▂',
  Medium: '▂▄',
  High: '▂▄▆',
  Urgent: '▂▄▆█',
}

const badge = 'border-line inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs'

export function StatusBadge({ status }: { status: Status }) {
  return (
    <span className={badge}>
      <span aria-hidden="true">{statusIcons[status]}</span>
      {statusNames[status]}
    </span>
  )
}

export function PriorityBadge({ priority }: { priority: Priority }) {
  return (
    <span className={badge}>
      <span aria-hidden="true" className={priority === 'Urgent' ? 'text-danger' : 'text-accent'}>
        {priorityBars[priority]}
      </span>
      {priority} priority
    </span>
  )
}

const dateFormat = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeStyle: 'short' })

export function DateTime({ value }: { value: string }) {
  return <time dateTime={value}>{dateFormat.format(new Date(value))}</time>
}
