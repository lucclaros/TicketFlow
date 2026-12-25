import type { RunSource } from './run'

/** The passages a run cites, in the order its citations number them. */
export function SourceList({ sources }: { sources: RunSource[] }) {
  return (
    <ol className="space-y-2">
      {sources.map((source, index) => (
        <Source key={source.chunkId} number={index + 1} source={source} />
      ))}
    </ol>
  )
}

function Source({ number, source }: { number: number; source: RunSource }) {
  const place = source.page ? `page ${source.page}` : source.heading

  return (
    <li className="border-line rounded-lg border p-3 text-sm">
      <details>
        <summary className="cursor-pointer break-words">
          <span className="text-muted">{`[${number}] `}</span>
          <span className="font-medium">{source.title}</span>
          {place && <span className="text-muted"> · {place}</span>}
        </summary>
        <blockquote className="border-line mt-2 border-l-4 pl-3 break-words whitespace-pre-wrap">
          {source.text}
        </blockquote>
      </details>
    </li>
  )
}
