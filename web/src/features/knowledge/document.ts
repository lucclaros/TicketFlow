export type DocumentStatus = 'Pending' | 'Ready' | 'Failed'
export type Audience = 'Staff' | 'Everyone'

export type IngestionJob = {
  id: string
  kind: 'Ingest' | 'Reindex'
  status: 'Queued' | 'Running' | 'Succeeded' | 'Failed'
  attempts: number
  error: string | null
  createdAt: string
  finishedAt: string | null
}

export type KbDocument = {
  id: string
  title: string
  audience: Audience
  fileName: string
  sizeBytes: number
  status: DocumentStatus
  error: string | null
  createdAt: string
  chunkCount: number
  latestJob: IngestionJob | null
  /** The ticket it was made from. */
  sourceTicket: { id: string; number: number } | null
}

export type DocumentPage = { items: KbDocument[]; page: number; pageSize: number; totalCount: number }

export type DocumentDetail = {
  document: KbDocument
  jobs: IngestionJob[]
  chunks: { ordinal: number; heading: string | null; page: number | null; text: string }[]
}

/** The API's own limits, checked here first so that a large file is not sent for nothing. */
export const maxFileBytes = 5 * 1024 * 1024
export const titleMaxLength = 200
export const fileTypes = '.md,.markdown,.txt,.pdf'

export const documentStatuses: DocumentStatus[] = ['Pending', 'Ready', 'Failed']

export const audienceNames: Record<Audience, string> = {
  Staff: 'Support staff only',
  Everyone: 'Everyone',
}

export const jobKindNames: Record<IngestionJob['kind'], string> = {
  Ingest: 'Indexing',
  Reindex: 'Indexing again',
}

export const jobStatusNames: Record<IngestionJob['status'], string> = {
  Queued: 'waiting',
  Running: 'in progress',
  Succeeded: 'done',
  Failed: 'failed',
}

/** Whether the ingestion worker still has something to do for it, so it will change on its own. */
export const isBeingIndexed = ({ latestJob }: KbDocument) =>
  latestJob?.status === 'Queued' || latestJob?.status === 'Running'

export function fileSize(bytes: number) {
  if (bytes < 1024) return `${bytes} bytes`
  const kilobytes = bytes / 1024
  return kilobytes < 1024 ? `${kilobytes.toFixed(1)} KB` : `${(kilobytes / 1024).toFixed(1)} MB`
}

export const passages = (count: number) => `${count} ${count === 1 ? 'passage' : 'passages'}`
