import { useEffect } from 'react'
import { LoadError } from '../../components/LoadState'
import type { useResource } from '../../lib/useResource'
import { DateTime } from './TicketBadges'

type Issue = {
  status: 'Queued' | 'Created' | 'Failed' | 'Demo' | 'Unconfirmed'
  repository: string
  title: string
  body: string
  label: string
  approvedByName: string | null
  approvedAt: string | null
  attempts: number
  nextAttemptAt: string | null
  /** Why the last attempt failed. */
  error: string | null
  /** Only for one that is on GitHub, like its address. */
  number: number | null
  url: string | null
  isClosed: boolean
}

export type IssueOfTicket = { issue: Issue | null }

/** The ticket's issue on GitHub, for support staff. Most tickets have none, and then nothing is shown. */
export function GitHubIssue({ issue }: { issue: ReturnType<typeof useResource<IssueOfTicket>> }) {
  const { data, error, retry, reload } = issue
  const shown = data?.issue
  const wait = shown?.status === 'Queued' ? (shown.attempts === 0 ? 2_000 : 15_000) : undefined

  useEffect(() => {
    if (!wait) return
    const timer = setInterval(() => void reload(), wait)
    return () => clearInterval(timer)
  }, [wait, reload])

  if (!shown && error === undefined) return null

  return (
    <section aria-labelledby="github-heading" className="card space-y-3">
      <h2 id="github-heading" className="text-lg font-semibold">
        GitHub issue
      </h2>
      {!shown ? (
        <LoadError message="The GitHub issue could not be loaded." onRetry={retry} />
      ) : (
        <>
          <div role="status">
            <State {...shown} />
          </div>
          {shown.approvedByName && shown.approvedAt && (
            <p className="text-muted text-sm break-words">
              Approved by {shown.approvedByName}, <DateTime value={shown.approvedAt} />
            </p>
          )}
          <details className="text-sm" open={shown.status === 'Demo'}>
            <summary className="cursor-pointer">
              {shown.status === 'Demo' ? 'What would have been sent' : 'The text that was approved'}
            </summary>
            <div className="mt-2 space-y-2">
              <IssueText {...shown} />
            </div>
          </details>
        </>
      )}
    </section>
  )
}

function State({ status, repository, number, url, isClosed, error, nextAttemptAt }: Issue) {
  switch (status) {
    case 'Created':
      return (
        <p className="break-words">
          <a className="text-accent underline" href={url!} target="_blank" rel="noreferrer">
            {`${repository} #${number}`}
          </a>
          {isClosed ? ', closed on GitHub' : ', open on GitHub'}
        </p>
      )
    case 'Demo':
      return (
        <p className="border-danger rounded-lg border p-3 text-sm">
          Demo: nothing was sent to GitHub, and this issue does not exist.
        </p>
      )
    case 'Unconfirmed':
      return (
        <p className="border-danger text-danger rounded-lg border p-3 text-sm break-words">
          {`It may exist: GitHub did not always answer. Look for it in ${repository} before you do anything else. The last attempt: ${error}`}
        </p>
      )
    case 'Failed':
      return (
        <p className="border-danger text-danger rounded-lg border p-3 text-sm break-words">
          {`It was not created in ${repository}. ${error} To try again, ask the agent for another proposal.`}
        </p>
      )
    case 'Queued':
      return error && nextAttemptAt ? (
        <p className="text-sm break-words">
          {`Not in ${repository} yet. ${error} Next attempt: `}
          <DateTime value={nextAttemptAt} />
        </p>
      ) : (
        <p className="text-sm break-words">{`Being sent to ${repository}…`}</p>
      )
  }
}

/** The whole text of an issue, as plain text: also the marker, which is invisible on GitHub. */
export function IssueText({ title, body, label }: { title: string; body: string; label: string }) {
  return (
    <>
      <blockquote className="border-line border-l-4 pl-3 text-sm break-words whitespace-pre-wrap">
        <strong>{title}</strong>
        {`\n\n${body}`}
      </blockquote>
      <p className="text-muted text-sm">{`Label: ${label}`}</p>
    </>
  )
}
