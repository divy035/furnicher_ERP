import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { ItemCategory, ItemResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { FormError, LoadError, Loading } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useT } from '../../i18n/i18nContext'
import { parseDecimal } from '../../lib/money'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

/** One screen for both "New item" (/items/new) and "Edit item" (/items/:id/edit). */
export function ItemFormPage() {
  const { itemId } = useParams()
  if (itemId === undefined) {
    return <ItemForm item={null} onReload={() => undefined} />
  }
  if (!isGuid(itemId)) {
    return <NotFoundPage />
  }
  return <EditItem itemId={itemId} />
}

function EditItem({ itemId }: { itemId: string }) {
  const { data, error, reload } = useApiData<ItemResponse>(`/api/v1/items/${itemId}`, { keepPreviousData: true })

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this item" />
  }
  if (!data) {
    return <Loading what="item" />
  }
  // key: when newer data arrives (after "Load the latest version") the form starts again from it.
  return <ItemForm key={data.rowVersion} item={data} onReload={reload} />
}

type Errors = Partial<Record<'code' | 'name' | 'unit' | 'sellingPrice' | 'costPrice' | 'openingStock', string>>

function ItemForm({ item, onReload }: { item: ItemResponse | null; onReload: () => void }) {
  const t = useT()
  const navigate = useNavigate()
  const isAdmin = useIsAdmin()
  const editing = item !== null

  const [code, setCode] = useState('')
  const [name, setName] = useState(item?.name ?? '')
  const [categoryId, setCategoryId] = useState(item?.categoryId ?? '')
  const [unit, setUnit] = useState(item?.unit ?? 'pcs')
  const [sellingPrice, setSellingPrice] = useState(item ? String(item.sellingPrice) : '')
  const [costPrice, setCostPrice] = useState(item?.costPrice == null ? '' : String(item.costPrice))
  const [description, setDescription] = useState(item?.description ?? '')
  const [tracksStock, setTracksStock] = useState(item?.tracksStock ?? true)
  const [openingStock, setOpeningStock] = useState('')

  const [localErrors, setLocalErrors] = useState<Errors>({})
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  const categories = useApiData<ItemCategory[]>('/api/v1/item-categories?status=All')
  // New items can only use active categories; an old item may keep its (now inactive) category.
  const categoryOptions = [
    { value: '', label: 'No category' },
    ...(categories.data ?? [])
      .filter((category) => category.isActive || category.id === item?.categoryId)
      .map((category) => ({ value: category.id, label: category.isActive ? category.name : t('{name} (inactive)', { name: category.name }) })),
  ]

  function edited<T>(key: keyof Errors | null, setter: (value: T) => void) {
    return (value: T) => {
      setter(value)
      if (key) {
        setLocalErrors((previous) => ({ ...previous, [key]: undefined }))
      }
      // A "check this box" error from the server goes away once the user starts fixing things; a duplicate code too.
      setServerError((previous) => (previous && previous.code !== 'stale_data' && (previous.status === 400 || previous.status === 409) ? null : previous))
    }
  }

  const changedByOthers = serverError?.code === 'stale_data'
  const duplicateCode = !editing && serverError?.status === 409 && !changedByOthers

  function errorFor(key: keyof Errors, ...serverKeys: string[]): string | undefined {
    return localErrors[key] ?? fieldError(serverError, ...serverKeys)
  }

  const price = parseDecimal(sellingPrice, 2)
  const cost = costPrice.trim() === '' ? null : parseDecimal(costPrice, 2)
  const opening = openingStock.trim() === '' ? 0 : parseDecimal(openingStock, 3)

  function validate(): Errors {
    const errors: Errors = {}
    if (!editing && !code.trim()) {
      errors.code = 'Enter an item code, for example SOFA-3S.'
    }
    if (!name.trim()) {
      errors.name = 'Enter the item name.'
    }
    if (!unit.trim()) {
      errors.unit = 'Enter the unit, for example pcs, set or sq ft.'
    }
    if (price === null) {
      errors.sellingPrice = 'Enter the selling price, like 24999 or 24999.50.'
    }
    if (isAdmin && costPrice.trim() !== '' && cost === null) {
      errors.costPrice = 'Enter the cost price with at most 2 decimals, or leave it empty.'
    }
    if (!editing && tracksStock && opening === null) {
      errors.openingStock = 'Enter the quantity you have now, with at most 3 decimals, or leave it empty for 0.'
    }
    return errors
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const errors = validate()
    setLocalErrors(errors)
    if (Object.values(errors).some(Boolean)) {
      return
    }

    const details = {
      name: name.trim(),
      categoryId: categoryId || null,
      description: description.trim() || null,
      unit: unit.trim(),
      sellingPrice: price,
      // Staff never send a cost price (the server refuses it); an Admin may clear it by leaving the box empty.
      costPrice: isAdmin ? cost : null,
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const saved = item
        ? await apiRequest<ItemResponse>(`/api/v1/items/${item.id}`, { method: 'PUT', body: { ...details, rowVersion: item.rowVersion } })
        : await apiRequest<ItemResponse>('/api/v1/items', {
            method: 'POST',
            body: { ...details, code: code.trim(), tracksStock, openingStock: tracksStock ? opening : 0 },
          })
      navigate(`/items/${saved.id}`, { state: { notice: item ? t('Item details saved.') : t('Item {code} ({name}) added.', { code: saved.code, name: saved.name }) } })
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  const backTo = item ? `/items/${item.id}` : '/items'

  return (
    <section aria-labelledby="item-form-heading">
      <p>
        <Link to={backTo} className="back-link">{item ? t('← Back to {name}', { name: item.name }) : t('← Back to items')}</Link>
      </p>
      <h1 id="item-form-heading">{item ? t('Edit {name}', { name: item.name }) : t('New item')}</h1>
      {item && (
        <p className="muted">
          {t(
            'Item code {code}. The code and whether stock is counted cannot be changed. The stock quantity changes only through sales, “Receive stock” and Admin adjustments, so every change is on record.',
            { code: item.code },
          )}
        </p>
      )}

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {serverError && !duplicateCode && (
          <FormError>
            {t(serverError.message)}
            {changedByOthers && (
              <>
                {' '}
                <button type="button" className="button button-outline" onClick={onReload}>
                  {t('Load the latest version')}
                </button>
              </>
            )}
          </FormError>
        )}

        {!editing && (
          <TextField
            id="item-code"
            label="Item code"
            required
            value={code}
            onChange={edited('code', setCode)}
            maxLength={50}
            autoComplete="off"
            hint="Your own short code, like SOFA-3S. Capital letters are used. It cannot be changed later."
            error={errorFor('code', 'code') ?? (duplicateCode ? serverError?.message : undefined)}
          />
        )}
        <TextField id="item-name" label="Name" required value={name} onChange={edited('name', setName)} maxLength={200} autoComplete="off" error={errorFor('name', 'name')} />
        <SelectField
          id="item-category"
          label="Category (optional)"
          value={categoryId}
          onChange={edited(null, setCategoryId)}
          options={categoryOptions}
          error={fieldError(serverError, 'categoryId')}
        />
        <TextField
          id="item-unit"
          label="Unit"
          required
          value={unit}
          onChange={edited('unit', setUnit)}
          maxLength={20}
          autoComplete="off"
          hint="How it is counted: pcs, set, sq ft, job…"
          error={errorFor('unit', 'unit')}
        />
        <TextField
          id="item-price"
          label="Selling price (₹)"
          required
          inputMode="decimal"
          autoComplete="off"
          value={sellingPrice}
          onChange={edited('sellingPrice', setSellingPrice)}
          hint="Per unit. Staff can still change the price on an invoice line."
          error={errorFor('sellingPrice', 'sellingPrice')}
        />
        {isAdmin && (
          <TextField
            id="item-cost"
            label="Cost price (₹, optional)"
            inputMode="decimal"
            autoComplete="off"
            value={costPrice}
            onChange={edited('costPrice', setCostPrice)}
            hint="What it costs you. Only an Admin can see or change this."
            error={errorFor('costPrice', 'costPrice')}
          />
        )}
        <TextField id="item-description" label="Description (optional)" multiline rows={3} value={description} onChange={edited(null, setDescription)} maxLength={1000} error={fieldError(serverError, 'description')} />

        {!editing && (
          <fieldset className="form-section">
            <legend>{t('Stock')}</legend>
            <label className="checkbox-label">
              <input type="checkbox" checked={tracksStock} onChange={(event) => setTracksStock(event.target.checked)} />
              {t('Count stock for this item')}
            </label>
            <p className="muted small">{t('Untick this for services such as delivery or repair, which are sold but never kept in stock.')}</p>
            {tracksStock && (
              <TextField
                id="item-opening-stock"
                label="Quantity in stock now"
                inputMode="decimal"
                autoComplete="off"
                value={openingStock}
                onChange={edited('openingStock', setOpeningStock)}
                hint="Leave empty for 0. This becomes the first entry in the item's stock history."
                error={errorFor('openingStock', 'openingStock')}
              />
            )}
          </fieldset>
        )}

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Saving…') : t('Save item')}
          </button>
          <Link to={backTo} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
