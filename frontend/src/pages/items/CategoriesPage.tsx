import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { ItemCategory } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { FormError, LoadError, Loading } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'

/**
 * Item categories (Sofas, Beds, ...). Staff and Admin can add a category; renaming and switching a category
 * on or off is for Admin. A category that is switched off stays on its old items but cannot be given to new ones.
 */
export function CategoriesPage() {
  const isAdmin = useIsAdmin()
  const { data, error, reload } = useApiData<ItemCategory[]>('/api/v1/item-categories?status=All', { keepPreviousData: true })

  return (
    <section aria-labelledby="categories-heading">
      <p>
        <Link to="/items">← All items</Link>
      </p>
      <h1 id="categories-heading">Item categories</h1>

      <AddCategoryForm onAdded={reload} />

      {error && <LoadError error={error} onRetry={reload} what="categories" />}
      {!error && !data && <Loading what="categories" />}

      {data && data.length === 0 && (
        <div className="empty-state">
          <p>No categories yet. Add one above, for example “Sofas” or “Beds”.</p>
        </div>
      )}

      {data && data.length > 0 && (
        <div className="table-wrap">
          <table className="data-table card-table categories-table">
            <caption className="sr-only">Item categories</caption>
            <thead>
              <tr>
                <th scope="col">Category</th>
                <th scope="col" className="num">Items</th>
                {isAdmin && <th scope="col">Actions</th>}
              </tr>
            </thead>
            <tbody>
              {data.map((category) => (
                <CategoryRow key={category.id} category={category} isAdmin={isAdmin} onChanged={reload} />
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function AddCategoryForm({ onAdded }: { onAdded: () => void }) {
  const [name, setName] = useState('')
  const [localError, setLocalError] = useState<string | undefined>()
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const [added, setAdded] = useState<string | null>(null)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    if (!name.trim()) {
      setLocalError('Enter the category name.')
      return
    }
    setSubmitting(true)
    setServerError(null)
    setAdded(null)
    try {
      const created = await apiRequest<ItemCategory>('/api/v1/item-categories', { method: 'POST', body: { name: name.trim() } })
      setName('')
      setAdded(`Category “${created.name}” added.`)
      onAdded()
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
    } finally {
      setSubmitting(false)
    }
  }

  const nameProblem = localError ?? fieldError(serverError, 'name') ?? (serverError?.status === 409 ? serverError.message : undefined)
  const otherProblem = serverError && !nameProblem ? serverError.message : null

  return (
    <form className="toolbar" onSubmit={handleSubmit} noValidate aria-label="Add a category">
      {otherProblem && <FormError>{otherProblem}</FormError>}
      <TextField
        id="category-name"
        label="New category"
        value={name}
        onChange={(value) => {
          setName(value)
          setLocalError(undefined)
          setServerError(null)
          setAdded(null)
        }}
        maxLength={100}
        autoComplete="off"
        error={nameProblem}
        hint={added ?? undefined}
      />
      <button type="submit" className="button button-primary button-inline" disabled={submitting}>
        {submitting ? 'Adding…' : 'Add category'}
      </button>
    </form>
  )
}

function CategoryRow({ category, isAdmin, onChanged }: { category: ItemCategory; isAdmin: boolean; onChanged: () => void }) {
  const [renaming, setRenaming] = useState(false)
  const [name, setName] = useState(category.name)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<ApiError | null>(null)

  async function run(request: () => Promise<unknown>, onSuccess?: () => void) {
    setBusy(true)
    setError(null)
    try {
      await request()
      onSuccess?.()
      onChanged()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
    } finally {
      setBusy(false)
    }
  }

  function saveName(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!name.trim()) {
      setError(new ApiError(400, 'Invalid', 'Enter the category name.', { name: ['Enter the category name.'] }))
      return
    }
    void run(
      () => apiRequest<ItemCategory>(`/api/v1/item-categories/${category.id}`, { method: 'PUT', body: { name: name.trim() } }),
      () => setRenaming(false),
    )
  }

  const toggle = category.isActive ? 'deactivate' : 'activate'

  return (
    <tr>
      <td data-label="Category">
        {renaming ? (
          <form onSubmit={saveName} noValidate aria-label={`Rename ${category.name}`}>
            <TextField
              id={`rename-${category.id}`}
              label="Category name"
              value={name}
              onChange={(value) => {
                setName(value)
                setError(null)
              }}
              maxLength={100}
              autoComplete="off"
              error={fieldError(error, 'name') ?? (error?.status === 409 ? error.message : undefined)}
            />
            <div className="button-row">
              <button type="submit" className="button button-primary button-inline" disabled={busy}>
                {busy ? 'Saving…' : 'Save name'}
              </button>
              <button
                type="button"
                className="button button-outline button-inline"
                disabled={busy}
                onClick={() => {
                  setRenaming(false)
                  setName(category.name)
                  setError(null)
                }}
              >
                Cancel
              </button>
            </div>
          </form>
        ) : (
          <>
            {category.name}
            {!category.isActive && <span className="tag tag-warning"> Inactive</span>}
          </>
        )}
        {error && !fieldError(error, 'name') && error.status !== 409 && (
          <p className="field-error" role="alert">
            {error.message}
          </p>
        )}
      </td>
      <td data-label="Items" className="num">
        <Link to={`/items?categoryId=${category.id}&status=All`}>{category.itemCount}</Link>
      </td>
      {isAdmin && (
        <td data-label="Actions">
          {!renaming && (
            <div className="button-row">
              <button type="button" className="button button-outline" disabled={busy} onClick={() => setRenaming(true)}>
                Rename
              </button>
              <button
                type="button"
                className="button button-outline"
                disabled={busy}
                onClick={() => void run(() => apiRequest<ItemCategory>(`/api/v1/item-categories/${category.id}/${toggle}`, { method: 'POST' }))}
              >
                {category.isActive ? 'Deactivate' : 'Activate'}
              </button>
            </div>
          )}
        </td>
      )}
    </tr>
  )
}
