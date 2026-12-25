type Props = {
  /** The text that a requester would read. */
  text: string
  readStaffDocuments?: boolean
  readOtherTickets?: boolean
}

/** What the model read and a requester may not see. Its text can repeat it. */
export function ReadWarning({ text, readStaffDocuments, readOtherTickets }: Props) {
  const read = [
    ...(readStaffDocuments ? ['documents that only staff may see'] : []),
    ...(readOtherTickets ? ['tickets of other people'] : []),
  ].join(' and ')

  return (
    read && (
      <p className="border-danger rounded-lg border p-3 text-sm">
        {`The model read ${read}. Check that the ${text} repeats nothing from them.`}
      </p>
    )
  )
}
