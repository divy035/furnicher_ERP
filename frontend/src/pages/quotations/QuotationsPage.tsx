import { Link } from 'react-router-dom'
import type { PagedResult, QuotationListItem } from '../../api/types'
import { DateRangeFields, RangeProblem } from '../../components/DateRange'
import { ExportButtons } from '../../components/ExportButtons'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { ListSearch } from '../../components/ListSearch'
import { Pagination } from '../../components/Pagination'
import { useApiData } from '../../hooks/useApiData'
import { showing, useCellLabel, useT } from '../../i18n/i18nContext'
import { readChoice, readDate, useListParams } from '../../hooks/useListParams'
import { formatDate, isRangeInvalid } from '../../lib/dates'
import { formatMoney } from '../../lib/money'

const PAGE_SIZE = 20

const SORTS = {
  newest: { label: 'Newest first', sortBy: 'QuotationDate', sortDirection: 'Desc' },
  oldest: { label: 'Oldest first', sortBy: 'QuotationDate', sortDirection: 'Asc' },
  'total-high': { label: 'Total: highest first', sortBy: 'Total', sortDirection: 'Desc' },
  number: { label: 'Quotation number', sortBy: 'QuotationNumber', sortDirection: 'Desc' },
  party: { label: 'Party (A to Z)', sortBy: 'ToName', sortDirection: 'Asc' },
} as const
type SortKey = keyof typeof SORTS

/**
 * Every quotation, newest first. A quotation is only an estimate: it does not change any khata or stock.
 */
export function QuotationsPage() {
  const t = useT()
  const cell = useCellLabel()
  const { params, search, searchText, onSearchInput, change, clearAll, page } = useListParams()
  const sort = readChoice(params.get('sort'), Object.keys(SORTS) as SortKey[], 'newest')
  const from = readDate(params.get('from'))
  const to = readDate(params.get('to'))
  const sortRule = SORTS[sort]
  const rangeInvalid = isRangeInvalid(from, to)

  /** The screen's filters; the Excel/PDF download uses the same ones (without paging). */
  const filters: Record<string, string> = {
    ...(search ? { search } : {}),
    ...(from ? { from } : {}),
    ...(to ? { to } : {}),
    sortBy: sortRule.sortBy,
    sortDirection: sortRule.sortDirection,
  }
  const list = useApiData<PagedResult<QuotationListItem>>(
    rangeInvalid
      ? null
      : `/api/v1/quotations?${new URLSearchParams({
          ...filters,
          page: String(page),
          pageSize: String(PAGE_SIZE),
        })}`,
    { keepPreviousData: true },
  )

  const filtered = search !== '' || from !== '' || to !== ''
  const data = list.data
  const suggestions =
    data && !list.loading && search !== '' && searchText.trim() === search
      ? data.items.slice(0, 5).map((quotation) => ({
          id: quotation.id,
          title: `${quotation.quotationNumber} · ${quotation.toName}`,
          detail: `${formatDate(quotation.quotationDate)} · ${formatMoney(quotation.grandTotal)}`,
          to: `/quotations/${quotation.id}`,
        }))
      : undefined

  return (
    <section aria-labelledby="quotations-heading">
      <div className="page-head">
        <h1 id="quotations-heading">{t('Quotations')}</h1>
        <Link to="/quotations/new" className="button button-primary button-inline">
          {t('+ New quotation')}
        </Link>
      </div>

      <form className="toolbar list-toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <ListSearch
          id="quotation-search"
          label="Search quotations"
          placeholder="Quotation number, party name or address"
          value={searchText}
          onChange={onSearchInput}
          suggestions={suggestions}
        />
        <DateRangeFields idPrefix="quotation" what="Quotation date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField
          id="quotation-sort"
          label="Sort by"
          value={sort}
          onChange={(value) => change({ sort: value })}
          options={(Object.keys(SORTS) as SortKey[]).map((key) => ({ value: key, label: SORTS[key].label }))}
        />
      </form>

      {rangeInvalid && <RangeProblem />}
      {list.error && <LoadError error={list.error} onRetry={list.reload} what="quotations" />}
      {!rangeInvalid && !list.error && !data && <Loading what="quotations" />}

      {data && !rangeInvalid && data.totalCount === 0 && (
        <div className="empty-state">
          {filtered ? (
            <>
              <h2>{t('No quotations match')}</h2>
              <p>{t('Nothing matches your search or filter.')}</p>
              <button type="button" className="button button-outline" onClick={() => clearAll([])}>
                {t('Clear search and filters')}
              </button>
            </>
          ) : (
            <>
              <h2>{t('No quotations yet')}</h2>
              <p>{t('Make your first quotation: write the item, its size in inches and nangs, and the amount is worked out for you.')}</p>
              <Link to="/quotations/new" className="button button-primary button-inline">
                {t('+ New quotation')}
              </Link>
            </>
          )}
        </div>
      )}

      {data && !rangeInvalid && data.totalCount > 0 && (
        <div aria-busy={list.loading}>
          <div className="table-wrap">
            <table className="data-table card-table">
              <caption className="sr-only">{t('Quotations')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('Quotation')}</th>
                  <th scope="col">{t('Date')}</th>
                  <th scope="col">{t('To')}</th>
                  <th scope="col" className="num">{t('Items')}</th>
                  <th scope="col" className="num">{t('Grand total')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((q) => (
                  <tr key={q.id}>
                    <td {...cell('Quotation')}>
                      <Link to={`/quotations/${q.id}`}>{q.quotationNumber}</Link>
                      {q.invoiceNumber && <span className="tag tag-success"> {t('Invoiced {number}', { number: q.invoiceNumber })}</span>}
                    </td>
                    <td {...cell('Date')}>{formatDate(q.quotationDate)}</td>
                    <td {...cell('To')}>
                      {q.toName}
                      {q.toAddress && <span className="muted small"> · {q.toAddress.split('\n')[0]}</span>}
                    </td>
                    <td {...cell('Items')} className="num">{q.lineCount}</td>
                    <td {...cell('Grand total')} className="num">{formatMoney(q.grandTotal)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            label="Quotation pages"
            page={data.page}
            totalPages={data.totalPages}
            onPage={(next) => change({ page: String(next) }, true)}
            summary={showing(t, data)}
          />
          <ExportButtons base="/api/v1/quotations/export" query={new URLSearchParams(filters).toString()} adminOnly fileStem="quotations" />
        </div>
      )}
    </section>
  )
}
