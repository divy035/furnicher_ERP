import { useState } from 'react'
import { Link } from 'react-router-dom'
import type { CustomerListItem, PagedResult } from '../../api/types'
import { BackLink } from '../../components/BackLink'
import { BalanceAmount } from '../../components/BalanceAmount'
import { LoadError } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useDebouncedValue } from '../../hooks/useDebouncedValue'
import { useCellLabel, useT } from '../../i18n/i18nContext'

const KINDS = {
  sale: { title: 'New invoice', back: '/sales', backLabel: '← All invoices', action: 'Make invoice' },
  payment: { title: 'New receipt', back: '/payments', backLabel: '← All receipts', action: 'Record payment' },
} as const

/**
 * Step 1 of a new invoice or receipt: choose the customer. An invoice and a payment always belong to one
 * customer's khata, so the form itself (step 2) is the customer's own sale / payment form, which the server
 * already checks. Only active customers are listed (the server refuses sales and payments for inactive ones).
 */
export function ChooseCustomerPage({ kind }: { kind: keyof typeof KINDS }) {
  const t = useT()
  const cell = useCellLabel()
  const settings = KINDS[kind]
  const [text, setText] = useState('')
  const search = useDebouncedValue(text.trim(), 300)

  const list = useApiData<PagedResult<CustomerListItem>>(
    `/api/v1/customers?${new URLSearchParams({
      ...(search ? { search } : {}),
      status: 'Active',
      sortBy: search ? 'Name' : 'CreatedAt',
      sortDirection: search ? 'Asc' : 'Desc',
      page: '1',
      pageSize: '10',
    })}`,
    { keepPreviousData: true },
  )
  const data = list.data

  return (
    <section aria-labelledby="choose-customer-heading">
      <BackLink to={settings.back}>{t(settings.backLabel)}</BackLink>
      <ol className="steps" aria-label={t('Steps')}>
        <li aria-current="step">{t('1. Choose the customer')}</li>
        <li>{t('2. Fill in the details')}</li>
      </ol>
      <h1 id="choose-customer-heading">{t(settings.title)}</h1>
      <p className="muted">{t('Choose the customer this is for. Type a name, phone number or customer code.')}</p>

      <form className="toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <TextField id="choose-customer-search" label="Find the customer" value={text} onChange={setText} autoComplete="off" maxLength={100} />
      </form>

      {list.error && <LoadError error={list.error} onRetry={list.reload} what="customers" />}
      {!list.error && !data && <p className="muted">{t('Loading…')}</p>}

      {data && data.items.length === 0 && (
        <div className="empty-state">
          <p>{search ? t('No active customer matches “{text}”.', { text: search }) : t('No customers yet')}</p>
          <Link to="/customers/new" className="button button-primary button-inline">
            {t('+ New customer')}
          </Link>
        </div>
      )}

      {data && data.items.length > 0 && (
        <div className="table-wrap" aria-busy={list.loading}>
          <table className="data-table">
            <caption className="sr-only">{t('Customers to choose from')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('Code')}</th>
                <th scope="col">{t('Customer')}</th>
                <th scope="col">{t('Phone')}</th>
                <th scope="col" className="num">{t('Balance')}</th>
                <th scope="col">
                  <span className="sr-only">{t('Choose')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((customer) => (
                <tr key={customer.id}>
                  <td {...cell('Code')}>{customer.code}</td>
                  <td {...cell('Customer')}>{customer.name}</td>
                  <td {...cell('Phone')}>{customer.phone}</td>
                  <td {...cell('Balance')} className="num">
                    <BalanceAmount balance={customer.balance} status={customer.balanceStatus} />
                  </td>
                  <td>
                    <Link
                      to={`/customers/${customer.id}/${kind}`}
                      className="button button-primary button-inline button-small"
                      aria-label={t('{action} for {name}', { action: t(settings.action), name: customer.name })}
                    >
                      {t('Choose')}
                    </Link>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {data.totalCount > data.items.length && (
            <p className="muted small">{t('Showing {shown} of {total}. Type more of the name to find others.', { shown: data.items.length, total: data.totalCount })}</p>
          )}
        </div>
      )}

      <p className="muted small">
        {t('Customer not in the list?')} <Link to="/customers/new">{t('+ New customer')}</Link>
      </p>
    </section>
  )
}
