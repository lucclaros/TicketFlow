import { formatCost, type RunStep, type RunUsage } from './run'

const count = new Intl.NumberFormat('en-US')

/** What a run did, step by step, and who decided each one: the model, or the code around it. */
export function Trace({ steps, usage }: { steps: RunStep[]; usage?: RunUsage }) {
  return (
    <div className="mt-2 space-y-2 text-sm">
      <ol className="list-decimal space-y-1 pl-5">
        {steps.map((step) => (
          <li key={step.ordinal} className="break-words">
            <span className="border-line mr-1 rounded-full border px-2 py-0.5 text-xs font-medium">
              {step.kind === 'Model' ? 'Model' : 'Code'}
            </span>
            <span className="text-muted">{step.summary}</span>
          </li>
        ))}
      </ol>
      {usage && (
        <p className="text-muted">
          {`Model calls: ${usage.calls}${usage.failedCalls > 0 ? ` (${usage.failedCalls} failed)` : ''}. Tokens read: ${count.format(usage.inputTokens)}, written: ${count.format(usage.outputTokens)}. Cost: ${formatCost(usage.cost)}.`}
        </p>
      )}
    </div>
  )
}
