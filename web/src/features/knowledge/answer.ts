import type { Run, RunSource } from '../ai/run'

export const questionMaxLength = 500


export type AnswerResult = {
  answerable: boolean
  reason: 'no_sources' | 'not_in_sources' | 'invalid_answer' | null
  answer: string | null
  sources: RunSource[]
}

export type AnswerRun = Run & { question: string; result: AnswerResult | null }

/** Why there is no answer, for people. */
export const abstentions: Record<NonNullable<AnswerResult['reason']>, string> = {
  no_sources: 'The knowledge base has nothing close enough to this question.',
  not_in_sources: 'The closest documents do not answer this question.',
  invalid_answer: 'The model could not give an answer backed by the sources, so none is shown.',
}
