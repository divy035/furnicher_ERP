import { useState, type FormEvent } from 'react'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { BusinessProfile } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { BackLink } from '../../components/BackLink'
import { FormError, LoadError, Loading, Notice } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useT } from '../../i18n/i18nContext'

/**
 * The business details printed at the top of every quotation (name, owner, mobile, tagline, address, GSTIN).
 * Everyone can see them; only an Admin can change them (the server enforces this too).
 */
export function BusinessSettingsPage() {
  const { data, error, reload } = useApiData<BusinessProfile>('/api/v1/settings/business')
  if (error) {
    return <LoadError error={error} onRetry={reload} what="the business details" />
  }
  if (!data) {
    return <Loading what="business details" />
  }
  return <BusinessForm profile={data} />
}

function BusinessForm({ profile }: { profile: BusinessProfile }) {
  const t = useT()
  const isAdmin = useIsAdmin()
  const [form, setForm] = useState({
    businessName: profile.businessName,
    ownerName: profile.ownerName ?? '',
    phone: profile.phone ?? '',
    tagline: profile.tagline ?? '',
    email: profile.email ?? '',
    address: profile.address ?? '',
    gstNumber: profile.gstNumber ?? '',
  })
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [saving, setSaving] = useState(false)
  const [saved, setSaved] = useState(false)

  function set(field: keyof typeof form) {
    return (value: string) => {
      setForm((previous) => ({ ...previous, [field]: value }))
      setSaved(false)
      setServerError((previous) => (previous?.status === 400 ? null : previous))
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving) {
      return
    }
    setSaving(true)
    setServerError(null)
    try {
      await apiRequest<BusinessProfile>('/api/v1/settings/business', {
        method: 'PUT',
        body: {
          businessName: form.businessName,
          ownerName: form.ownerName.trim() || null,
          phone: form.phone.trim() || null,
          tagline: form.tagline.trim() || null,
          email: form.email.trim() || null,
          address: form.address.trim() || null,
          gstNumber: form.gstNumber.trim() || null,
        },
      })
      setSaved(true)
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
    } finally {
      setSaving(false)
    }
  }

  const readOnly = !isAdmin

  return (
    <section aria-labelledby="settings-heading">
      <BackLink to="/dashboard">{t('← Back to the Dashboard')}</BackLink>
      <h1 id="settings-heading">{t('Business details')}</h1>
      <p className="muted">{t('These are printed at the top of every quotation.')}</p>
      {readOnly && <p className="muted small">{t('Only an Admin can change these details.')}</p>}
      {saved && <Notice onDismiss={() => setSaved(false)}>{t('Business details saved.')}</Notice>}

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {serverError && <FormError>{serverError.message}</FormError>}

        <TextField id="biz-name" label="Business name" required disabled={readOnly} maxLength={200} value={form.businessName} onChange={set('businessName')} error={fieldError(serverError, 'businessName')} hint="e.g. OM INTERIOR" />
        <TextField id="biz-owner" label="Owner / contact person" disabled={readOnly} maxLength={200} value={form.ownerName} onChange={set('ownerName')} error={fieldError(serverError, 'ownerName')} />
        <TextField id="biz-phone" label="Mobile" type="tel" inputMode="tel" disabled={readOnly} maxLength={30} value={form.phone} onChange={set('phone')} error={fieldError(serverError, 'phone')} />
        <TextField id="biz-tagline" label="Tagline" disabled={readOnly} maxLength={200} value={form.tagline} onChange={set('tagline')} error={fieldError(serverError, 'tagline')} hint="e.g. Furniture & Interior Works" />
        <TextField id="biz-address" label="Address (optional)" multiline rows={2} disabled={readOnly} maxLength={500} value={form.address} onChange={set('address')} error={fieldError(serverError, 'address')} />
        <TextField id="biz-email" label="Email (optional)" type="email" disabled={readOnly} maxLength={256} value={form.email} onChange={set('email')} error={fieldError(serverError, 'email')} />
        <TextField id="biz-gst" label="GSTIN (optional)" disabled={readOnly} maxLength={20} value={form.gstNumber} onChange={set('gstNumber')} error={fieldError(serverError, 'gstNumber')} />

        {isAdmin && (
          <div className="button-row">
            <button type="submit" className="button button-primary button-inline" disabled={saving}>
              {saving ? t('Saving…') : t('Save details')}
            </button>
          </div>
        )}
      </form>
    </section>
  )
}
