import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import { euro } from '../../utils/money'
import Modal from '../../components/ui/Modal'

interface Category {
  id: string
  name: string
  price?: number | null
}

export function QuickRegistrationModal({
  eventSlug, onClose, onCreated,
}: {
  eventSlug: string
  onClose: () => void
  onCreated: () => void
}) {
  const { t } = useTranslation()
  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [email, setEmail] = useState('')
  const [birthDate, setBirthDate] = useState('')
  const [address, setAddress] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [importantInfo, setImportantInfo] = useState('')
  const [agbAccepted, setAgbAccepted] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const { data: categories = [] } = useQuery({
    queryKey: ['checkin-categories', eventSlug],
    queryFn: () => apiClient.get<Category[]>(`/checkin/${eventSlug}/categories`).then(r => r.data),
  })

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (!categoryId) { setError(t('admin.quickRegistration.categoryRequired')); return }
    if (!agbAccepted) { setError(t('admin.quickRegistration.agbRequired')); return }

    setSubmitting(true)
    setError(null)

    const data = new FormData()
    data.append('firstName', firstName.trim())
    data.append('lastName', lastName.trim())
    data.append('email', email.trim())
    data.append('address', address.trim())
    data.append('birthDate', birthDate ? new Date(birthDate).toISOString() : '')
    data.append('participantCategoryId', categoryId)
    data.append('agbAccepted', 'true')
    // Anmeldung an der Tür: gleich bestätigt (steht sofort in der Check-in-Liste), in der Telemetrie keine Online-Anmeldung
    data.append('atDoor', 'true')
    if (importantInfo.trim()) data.append('importantInfo', importantInfo.trim())

    try {
      await apiClient.post(`/events/${eventSlug}/registrations`, data, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
      onCreated()
    } catch (err: unknown) {
      const status = (err as { response?: { status?: number } } | null)?.response?.status
      const serverError = errorText(err)
      if (status === 409) setError(serverError ?? t('admin.quickRegistration.alreadyExists'))
      else if (status === 429) setError(t('admin.quickRegistration.rateLimited'))
      else setError(serverError ?? t('admin.quickRegistration.createFailed'))
    } finally {
      setSubmitting(false)
    }
  }

  const inputStyle: React.CSSProperties = { width: '100%', padding: '0.5rem 0.6rem', borderRadius: 6, background: 'var(--ac-bg)', border: '1px solid var(--ac-line-soft)', color: 'var(--ac-fg-strong)', fontSize: '0.88rem', boxSizing: 'border-box' }
  const labelStyle: React.CSSProperties = { display: 'block', fontSize: '0.78rem', color: 'var(--ac-fg-muted)', marginBottom: '0.3rem' }

  return (
    <Modal onClose={onClose} title={t('admin.quickRegistration.title')} size="sm">
      <form onSubmit={handleSubmit} className="flex flex-col gap-3">
        <div className="flex gap-2">
          <div className="flex-1">
            <label style={labelStyle}>{t('admin.quickRegistration.firstName')}</label>
            <input required value={firstName} onChange={e => setFirstName(e.target.value)} style={inputStyle} />
          </div>
          <div className="flex-1">
            <label style={labelStyle}>{t('admin.quickRegistration.lastName')}</label>
            <input required value={lastName} onChange={e => setLastName(e.target.value)} style={inputStyle} />
          </div>
        </div>

        <div>
          <label style={labelStyle}>{t('admin.quickRegistration.email')}</label>
          <input required type="email" value={email} onChange={e => setEmail(e.target.value)} style={inputStyle} />
        </div>

        {/* Handy: Geburtstag und Ticketart untereinander, die Ticketart-Liste nennt auch den Preis */}
        <div className="max-md:flex-col flex gap-[0.75rem_0.5rem]">
          <div className="flex-1">
            <label style={labelStyle}>{t('admin.quickRegistration.birthDate')}</label>
            <input required type="date" value={birthDate} onChange={e => setBirthDate(e.target.value)} style={inputStyle} />
          </div>
          <div className="flex-1">
            <label style={labelStyle}>{t('admin.quickRegistration.ticketType')}</label>
            <select required value={categoryId} onChange={e => setCategoryId(e.target.value)} style={inputStyle}>
              <option value="">{t('admin.quickRegistration.choosePlaceholder')}</option>
              {categories.map(c => (
                <option key={c.id} value={c.id}>{c.name}{c.price != null ? ` (${euro(c.price)})` : ''}</option>
              ))}
            </select>
          </div>
        </div>

        <div>
          <label style={labelStyle}>{t('admin.quickRegistration.address')}</label>
          <input value={address} onChange={e => setAddress(e.target.value)} style={inputStyle} />
        </div>

        <div>
          <label style={labelStyle}>{t('admin.quickRegistration.importantInfo')}</label>
          <input value={importantInfo} onChange={e => setImportantInfo(e.target.value)} style={inputStyle} />
        </div>

        <label className="flex items-center gap-[0.4rem] text-[length:0.82rem] text-fg-normal">
          <input type="checkbox" checked={agbAccepted} onChange={e => setAgbAccepted(e.target.checked)} required />
          {t('admin.quickRegistration.agbAccepted')}
        </label>

        {error && <p className="text-fg-danger text-[length:0.82rem] m-0">{error}</p>}

        <button type="submit" disabled={submitting}
          className="p-[0.65rem] rounded-[8px] text-[length:0.9rem] font-bold bg-ac-success-bg-strong border border-ac-success-strong text-fg-success-bright" style={{ cursor: submitting ? 'default' : 'pointer' }}>
          {submitting ? t('admin.quickRegistration.creating') : t('admin.quickRegistration.submit')}
        </button>
      </form>
    </Modal>
  )
}
