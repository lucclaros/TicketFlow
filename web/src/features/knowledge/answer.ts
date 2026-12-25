export const questionMaxLength = 500

export type AnswerSource = {
  chunkId: string
  documentId: string
  title: string
  heading: string | null
  page: number | null
  text: string
}

export type AnswerResult = {
  answerable: boolean
  reason: 'no_sources' | 'not_in_sources' | 'invalid_answer' | null
  answer: string | null
  sources: AnswerSource[]
}

export type AnswerRun = {
  id: string
  status: 'Queued' | 'Running' | 'Succeeded' | 'Failed'
  question: string
  error: string | null
  result: AnswerResult | null
}

export const isOver = (run: AnswerRun) => run.status === 'Succeeded' || run.status === 'Failed'

/** Why there is no answer, for people. */
export const abstentions: Record<NonNullable<AnswerResult['reason']>, string> = {
  no_sources: 'The knowledge base has nothing close enough to this question.',
  not_in_sources: 'The closest documents do not answer this question.',
  invalid_answer: 'The model could not give an answer backed by the sources, so none is shown.',
}
