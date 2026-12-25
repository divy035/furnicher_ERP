import { Link, useParams } from 'react-router-dom'
import type { BusinessProfile, QuotationLineResponse, QuotationResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { LoadError, Loading, Notice } from '../../components/Feedback'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { formatUtcDate } from '../../lib/dates'
import { rupeesInWords } from '../../lib/amountInWords'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

const wholeRupees = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 0 })
const rate = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2 })
const size = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2, useGrouping: false })
const sqFt = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

/** "2026-12-14" -> "14-12-2026", as printed on the business's quotation. */
function formatQuotationDate(dateOnly: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(dateOnly)
  return match ? `${match[3]}-${match[2]}-${match[1]}` : dateOnly
}

/** "154 × 30 × 24", or "14.5 × 39" when there is no depth. */
function formatSize(line: Pick<QuotationLineResponse, 'lengthInch' | 'widthInch' | 'depthInch'>): string {
  return [line.lengthInch, line.widthInch, line.depthInch]
    .filter((value): value is number => value !== null)
    .map((value) => size.format(value))
    .join(' × ')
}

export function QuotationDetailPage() {
  const { quotationId } = useParams()
  if (!isGuid(quotationId)) {
    return <NotFoundPage />
  }
  return <QuotationDetail key={quotationId} quotationId={quotationId} />
}

function QuotationDetail({ quotationId }: { quotationId: string }) {
  const isAdmin = useIsAdmin()
  const [notice, dismissNotice] = useFlashNotice()
  const quotation = useApiData<QuotationResponse>(`/api/v1/quotations/${quotationId}`)
  const business = useApiData<BusinessProfile>('/api/v1/settings/business')

  if (quotation.error?.status === 404) {
    return <NotFoundPage />
  }
  if (quotation.error) {
    return <LoadError error={quotation.error} onRetry={quotation.reload} what="this quotation" />
  }
  if (business.error) {
    return <LoadError error={business.error} onRetry={business.reload} what="the business details" />
  }
  const q = quotation.data
  const b = business.data
  if (!q || !b) {
    return <Loading what="quotation" />
  }

  const terms = (q.terms ?? '').split('\n').map((t) => t.trim()).filter(Boolean)
  const headerIncomplete = !b.ownerName && !b.phone && !b.tagline

  return (
    <article aria-label={`Quotation ${q.quotationNumber}`}>
      <div className="no-print">
        <p>
          <Link to="/quotations">← All quotations</Link>
        </p>
        {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
        {headerIncomplete && (
          <div className="notice notice-warning" role="status">
            <p>
              The business name, owner and mobile at the top come from Settings.{' '}
              {isAdmin ? <Link to="/settings">Fill them in once in Settings</Link> : 'Ask an Admin to fill them in under Settings.'}
            </p>
          </div>
        )}
        <div className="button-row">
          <button type="button" className="button button-primary button-inline" onClick={() => window.print()}>
            Print / Save as PDF
          </button>
          <Link to={`/quotations/${q.id}/edit`} className="button button-outline button-inline">
            Edit
          </Link>
        </div>
        <p className="muted small">
          {q.quotationNumber} · created {formatUtcDate(q.createdAtUtc)}
          {q.createdBy && ` by ${q.createdBy}`}
          {q.updatedAtUtc && ` · last changed ${formatUtcDate(q.updatedAtUtc)}${q.updatedBy ? ` by ${q.updatedBy}` : ''}`}
        </p>
      </div>

      <div className="quote-sheet">
        <header className="quote-letterhead">
          <h1 className="quote-business">{b.businessName}</h1>
          {(b.ownerName || b.phone) && (
            <p className="quote-owner">
              {[b.ownerName, b.phone ? `Mobile: ${b.phone}` : null].filter(Boolean).join(' | ')}
            </p>
          )}
          {b.tagline && <p className="quote-tagline">{b.tagline}</p>}
          {b.address && <p className="quote-meta preserve-lines">{b.address}</p>}
          {(b.gstNumber || b.email) && (
            <p className="quote-meta">{[b.gstNumber ? `GSTIN: ${b.gstNumber}` : null, b.email].filter(Boolean).join(' | ')}</p>
          )}
        </header>

        <div className="quote-title-bar">QUOTATION</div>

        <div className="quote-party">
          <div>
            <p className="quote-to-label">To,</p>
            <p className="quote-to-name">{q.toName}</p>
            {q.toAddress && <p className="preserve-lines">{q.toAddress}</p>}
            {q.toPhone && <p>Mobile: {q.toPhone}</p>}
          </div>
          <div className="quote-date">
            <p>
              <strong>Date:</strong> {formatQuotationDate(q.quotationDate)}
            </p>
            <p className="quote-number">No.: {q.quotationNumber}</p>
          </div>
        </div>

        <table className="quote-table">
          <caption className="sr-only">Quotation items</caption>
          <thead>
            <tr>
              <th scope="col">No.</th>
              <th scope="col">Item Description</th>
              <th scope="col">
                Size (inch)
                <br />L × W × D
              </th>
              <th scope="col" className="num">Nangs</th>
              <th scope="col" className="num">Sq. Ft.</th>
              <th scope="col" className="num">Rate (₹)</th>
              <th scope="col" className="num">Amount (₹)</th>
            </tr>
          </thead>
          <tbody>
            {q.lines.map((line) => (
              <tr key={line.lineNumber}>
                <td>{line.lineNumber}</td>
                <td>{line.description}</td>
                <td className="quote-size">{formatSize(line)}</td>
                <td className="num">{line.nangs}</td>
                <td className="num">{sqFt.format(line.sqFt)}</td>
                <td className="num">{rate.format(line.rate)}</td>
                <td className="num">{wholeRupees.format(line.amount)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr className="quote-grand">
              <th scope="row" colSpan={6}>
                Grand Total
              </th>
              <td className="num">₹ {wholeRupees.format(q.grandTotal)}</td>
            </tr>
          </tfoot>
        </table>

        <p className="quote-words">
          <strong>Amount in words:</strong> {rupeesInWords(q.grandTotal)}
        </p>

        {terms.length > 0 && (
          <section className="quote-terms" aria-label="Terms and conditions">
            <h2>Terms &amp; Conditions</h2>
            <ul>
              {terms.map((term, index) => (
                <li key={index}>{term}</li>
              ))}
            </ul>
          </section>
        )}

        <div className="quote-sign">
          <p>For {b.businessName}</p>
          <p className="quote-sign-line">Authorised Signatory</p>
        </div>

        <footer className="quote-footer">Thank you for your business — {b.businessName}</footer>
      </div>
    </article>
  )
}
