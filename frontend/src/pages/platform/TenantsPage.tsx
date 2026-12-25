import { useState, type FormEvent } from 'react'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { TenantResponse } from '../../api/types'
import { FormError, LoadError, Loading, Notice } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { formatUtcDate } from '../../lib/dates'

const CODE_HINT = '3–30 characters: small letters, digits and “-”, e.g. om-interior. People type it on the login page.'

function asApiError(caught: unknown): ApiError {
  return caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500))
}

/**
 * Super Admin only: the list of businesses (tenants) on this installation. Here the platform owner
 * creates a new business together with its first Admin, renames it, changes its login code, or
 * switches it off. Nothing is ever deleted; a switched-off business keeps all its data.
 * The Super Admin never sees any business's customers, invoices or khata.
 */
export function TenantsPage() {
  const { data, error, reload } = useApiData<TenantResponse[]>('/api/v1/tenants', { keepPreviousData: true })
  const [created, setCreated] = useState<TenantResponse | null>(null)

  return (
    <section aria-labelledby="tenants-heading">
      <h1 id="tenants-heading">Businesses</h1>
      <p className="muted">Each business has its own customers, items, invoices and users. They never see each other’s data.</p>

      {created && (
        <Notice onDismiss={() => setCreated(null)}>
          Business “{created.name}” created. Its Admin logs in with business code <strong>{created.code}</strong>.
        </Notice>
      )}

      <CreateTenantForm
        onCreated={(tenant) => {
          setCreated(tenant)
          reload()
        }}
      />

      {error && <LoadError error={error} onRetry={reload} what="businesses" />}
      {!error && !data && <Loading what="businesses" />}

      {data && data.length === 0 && (
        <div className="empty-state">
          <p>No businesses yet. Create the first one above.</p>
        </div>
      )}

      {data && data.length > 0 && (
        <div className="table-wrap">
          <table className="data-table card-table">
            <caption className="sr-only">Businesses</caption>
            <thead>
              <tr>
                <th scope="col">Business</th>
                <th scope="col">Login code</th>
                <th scope="col" className="num">
                  Users
                </th>
                <th scope="col">Created</th>
                <th scope="col">Actions</th>
              </tr>
            </thead>
            <tbody>
              {data.map((tenant) => (
                <TenantRow key={tenant.id} tenant={tenant} onChanged={reload} />
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

const EMPTY_FORM = {
  code: '',
  name: '',
  adminUserName: '',
  adminFullName: '',
  adminPassword: '',
}

function CreateTenantForm({ onCreated }: { onCreated: (tenant: TenantResponse) => void }) {
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(EMPTY_FORM)
  const [missing, setMissing] = useState(false)
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [saving, setSaving] = useState(false)

  function set(field: keyof typeof form) {
    return (value: string) => {
      setForm((previous) => ({ ...previous, [field]: value }))
      setServerError((previous) => (previous?.status === 400 ? null : previous))
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving) {
      return
    }
    if (Object.values(form).some((value) => value.trim() === '')) {
      setMissing(true)
      return
    }
    setMissing(false)
    setSaving(true)
    setServerError(null)
    try {
      const tenant = await apiRequest<TenantResponse>('/api/v1/tenants', {
        method: 'POST',
        body: {
          code: form.code.trim().toLowerCase(),
          name: form.name.trim(),
          adminUserName: form.adminUserName.trim(),
          adminFullName: form.adminFullName.trim(),
          adminPassword: form.adminPassword,
        },
      })
      setForm(EMPTY_FORM) // the password is not kept on screen after use
      setOpen(false)
      onCreated(tenant)
    } catch (caught) {
      setServerError(asApiError(caught))
      setForm((previous) => ({ ...previous, adminPassword: '' }))
    } finally {
      setSaving(false)
    }
  }

  if (!open) {
    return (
      <div className="toolbar">
        <button type="button" className="button button-primary button-inline" onClick={() => setOpen(true)}>
          New business
        </button>
      </div>
    )
  }

  const required = (field: keyof typeof form) => (missing && form[field].trim() === '' ? 'This is required.' : undefined)
  const knownFields = ['code', 'name', 'adminUserName', 'adminFullName', 'adminPassword']
  const otherProblem = serverError && !knownFields.some((key) => fieldError(serverError, key)) ? serverError.message : null

  return (
    <form className="form-card" onSubmit={handleSubmit} noValidate aria-label="New business">
      <h2>New business</h2>
      {otherProblem && <FormError>{otherProblem}</FormError>}

      <TextField
        id="tenant-name"
        label="Business name"
        required
        maxLength={200}
        value={form.name}
        onChange={set('name')}
        error={required('name') ?? fieldError(serverError, 'name')}
        hint="e.g. OM INTERIOR"
      />
      <TextField
        id="tenant-code"
        label="Business code (for login)"
        required
        maxLength={30}
        autoComplete="off"
        value={form.code}
        onChange={set('code')}
        error={required('code') ?? fieldError(serverError, 'code')}
        hint={CODE_HINT}
      />

      <h3>First Admin of this business</h3>
      <TextField
        id="tenant-admin-full-name"
        label="Full name"
        required
        maxLength={100}
        autoComplete="off"
        value={form.adminFullName}
        onChange={set('adminFullName')}
        error={required('adminFullName') ?? fieldError(serverError, 'adminFullName')}
      />
      <TextField
        id="tenant-admin-user-name"
        label="User name"
        required
        maxLength={50}
        autoComplete="off"
        value={form.adminUserName}
        onChange={set('adminUserName')}
        error={required('adminUserName') ?? fieldError(serverError, 'adminUserName')}
      />
      <TextField
        id="tenant-admin-password"
        label="Password"
        type="password"
        required
        maxLength={128}
        autoComplete="new-password"
        value={form.adminPassword}
        onChange={set('adminPassword')}
        error={required('adminPassword') ?? fieldError(serverError, 'adminPassword')}
        hint="At least 10 characters. Give it to the business owner privately; they can change it after logging in."
      />

      <div className="button-row">
        <button type="submit" className="button button-primary button-inline" disabled={saving}>
          {saving ? 'Creating…' : 'Create business'}
        </button>
        <button
          type="button"
          className="button button-outline button-inline"
          disabled={saving}
          onClick={() => {
            setOpen(false)
            setForm(EMPTY_FORM)
            setServerError(null)
            setMissing(false)
          }}
        >
          Cancel
        </button>
      </div>
    </form>
  )
}

function TenantRow({ tenant, onChanged }: { tenant: TenantResponse; onChanged: () => void }) {
  const [editing, setEditing] = useState(false)
  const [name, setName] = useState(tenant.name)
  const [code, setCode] = useState(tenant.code)
  const [confirmingOff, setConfirmingOff] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<ApiError | null>(null)

  async function save(body: { code: string; name: string; isActive: boolean }, onSuccess?: () => void) {
    setBusy(true)
    setError(null)
    try {
      await apiRequest<TenantResponse>(`/api/v1/tenants/${tenant.id}`, {
        method: 'PUT',
        body,
      })
      onSuccess?.()
      onChanged()
    } catch (caught) {
      setError(asApiError(caught))
    } finally {
      setBusy(false)
    }
  }

  function saveEdit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void save(
      {
        code: code.trim().toLowerCase(),
        name: name.trim(),
        isActive: tenant.isActive,
      },
      () => setEditing(false),
    )
  }

  const generalError = error && !fieldError(error, 'code', 'name') ? error.message : null

  return (
    <tr>
      <td data-label="Business">
        {editing ? (
          <form onSubmit={saveEdit} noValidate aria-label={`Edit ${tenant.name}`}>
            <TextField
              id={`tenant-name-${tenant.id}`}
              label="Business name"
              required
              maxLength={200}
              value={name}
              onChange={setName}
              error={fieldError(error, 'name')}
            />
            <TextField
              id={`tenant-code-${tenant.id}`}
              label="Business code"
              required
              maxLength={30}
              autoComplete="off"
              value={code}
              onChange={setCode}
              error={fieldError(error, 'code')}
              hint="Changing the code means its users must type the new code to log in."
            />
            <div className="button-row">
              <button type="submit" className="button button-primary button-inline" disabled={busy}>
                {busy ? 'Saving…' : 'Save'}
              </button>
              <button
                type="button"
                className="button button-outline button-inline"
                disabled={busy}
                onClick={() => {
                  setEditing(false)
                  setName(tenant.name)
                  setCode(tenant.code)
                  setError(null)
                }}
              >
                Cancel
              </button>
            </div>
          </form>
        ) : (
          <>
            {tenant.name}
            {!tenant.isActive && <span className="tag tag-warning"> Inactive</span>}
          </>
        )}
        {generalError && (
          <p className="field-error" role="alert">
            {generalError}
          </p>
        )}
      </td>
      <td data-label="Login code">
        <code>{tenant.code}</code>
      </td>
      <td data-label="Users" className="num">
        {tenant.userCount}
      </td>
      <td data-label="Created">{formatUtcDate(tenant.createdAtUtc)}</td>
      <td data-label="Actions">
        {!editing && !confirmingOff && (
          <div className="button-row">
            <button type="button" className="button button-outline" disabled={busy} onClick={() => setEditing(true)}>
              Edit
            </button>
            {tenant.isActive ? (
              <button type="button" className="button button-outline" disabled={busy} onClick={() => setConfirmingOff(true)}>
                Deactivate
              </button>
            ) : (
              <button
                type="button"
                className="button button-outline"
                disabled={busy}
                onClick={() =>
                  void save({
                    code: tenant.code,
                    name: tenant.name,
                    isActive: true,
                  })
                }
              >
                {busy ? 'Activating…' : 'Activate'}
              </button>
            )}
          </div>
        )}
        {confirmingOff && (
          <div className="confirm-panel" role="group" aria-label={`Deactivate ${tenant.name}?`}>
            <p className="confirm-title">Deactivate “{tenant.name}”?</p>
            <p className="small">
              All its users are logged out at once and cannot log in. No data is deleted; you can activate it again later.
            </p>
            <div className="button-row">
              <button
                type="button"
                className="button button-danger"
                disabled={busy}
                onClick={() =>
                  void save({ code: tenant.code, name: tenant.name, isActive: false }, () => setConfirmingOff(false))
                }
              >
                {busy ? 'Deactivating…' : 'Yes, deactivate'}
              </button>
              <button type="button" className="button button-outline" disabled={busy} onClick={() => setConfirmingOff(false)}>
                Cancel
              </button>
            </div>
          </div>
        )}
      </td>
    </tr>
  )
}
