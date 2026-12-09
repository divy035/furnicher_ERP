interface PaginationProps {
  page: number
  totalPages: number
  onPage: (page: number) => void
  /** Names the control for screen readers, e.g. "Customers pages". */
  label: string
  previousLabel?: string
  nextLabel?: string
  /** Text next to the buttons, e.g. "Showing 21-40 of 93". */
  summary?: string
}

export function Pagination({ page, totalPages, onPage, label, previousLabel = 'Previous', nextLabel = 'Next', summary }: PaginationProps) {
  if (totalPages <= 1 && !summary) {
    return null
  }
  return (
    <nav className="pagination" aria-label={label}>
      {summary && <span className="pagination-summary">{summary}</span>}
      {totalPages > 1 && (
        <span className="pagination-buttons">
          <button type="button" className="button button-outline" disabled={page <= 1} onClick={() => onPage(page - 1)}>
            {previousLabel}
          </button>
          <span aria-current="page">
            Page {page} of {totalPages}
          </span>
          <button type="button" className="button button-outline" disabled={page >= totalPages} onClick={() => onPage(page + 1)}>
            {nextLabel}
          </button>
        </span>
      )}
    </nav>
  )
}
