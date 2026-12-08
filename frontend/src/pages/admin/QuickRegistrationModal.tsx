import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { euro } from '../../utils/money'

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
    } catch (err: any) {
      const status = err?.response?.status
      const serverError = err?.response?.data?.error
      if (status === 409) setError(serverError ?? t('admin.quickRegistration.alreadyExists'))
      else if (status === 429) setError(t('admin.quickRegistration.rateLimited'))
      else setError(serverError ?? t('admin.quickRegistration.createFailed'))
    } finally {
      setSubmitting(false)
    }
  }

  const inputStyle: React.CSSProperties = { width: '100%', padding: '0.5rem 0.6rem', borderRadius: 6, background: 'var(--ac-0d0d0d,#0d0d0d)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.88rem', boxSizing: 'border-box' }
  const labelStyle: React.CSSProperties = { display: 'block', fontSize: '0.78rem', color: 'var(--acf-888888,#888888)', marginBottom: '0.3rem' }

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', zIndex: 300, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: '1rem' }}
      onClick={onClose}>
      <form onSubmit={handleSubmit}
        style={{ background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 10, padding: '1.5rem', width: '100%', maxWidth: 420, maxHeight: '90dvh', overflowY: 'auto' }}
        onClick={e => e.stopPropagation()}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '1rem' }}>
          <h2 style={{ fontSize: '1.1rem', fontWeight: 700, color: 'var(--acf-e8e8e8,#e8e8e8)', margin: 0 }}>{t('admin.quickRegistration.title')}</h2>
          <button type="button" onClick={onClose} style={{ background: 'transparent', border: 0, color: 'var(--acf-888888,#888888)', fontSize: '1.3rem', cursor: 'pointer', lineHeight: 1, padding: '0.25rem', margin: '-0.25rem' }}>✕</button>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: '0.75rem' }}>
          <div style={{ display: 'flex', gap: '0.5rem' }}>
            <div style={{ flex: 1 }}>
              <label style={labelStyle}>{t('admin.quickRegistration.firstName')}</label>
              <input required value={firstName} onChange={e => setFirstName(e.target.value)} style={inputStyle} />
            </div>
            <div style={{ flex: 1 }}>
              <label style={labelStyle}>{t('admin.quickRegistration.lastName')}</label>
              <input required value={lastName} onChange={e => setLastName(e.target.value)} style={inputStyle} />
            </div>
          </div>

          <div>
            <label style={labelStyle}>{t('admin.quickRegistration.email')}</label>
            <input required type="email" value={email} onChange={e => setEmail(e.target.value)} style={inputStyle} />
          </div>

          {/* Handy: Geburtstag und Ticketart untereinander, die Ticketart-Liste nennt auch den Preis */}
          <div className="max-md:flex-col" style={{ display: 'flex', gap: '0.75rem 0.5rem' }}>
            <div style={{ flex: 1 }}>
              <label style={labelStyle}>{t('admin.quickRegistration.birthDate')}</label>
              <input required type="date" value={birthDate} onChange={e => setBirthDate(e.target.value)} style={inputStyle} />
            </div>
            <div style={{ flex: 1 }}>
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

          <label style={{ display: 'flex', alignItems: 'center', gap: '0.4rem', fontSize: '0.82rem', color: 'var(--acf-cccccc,#cccccc)' }}>
            <input type="checkbox" checked={agbAccepted} onChange={e => setAgbAccepted(e.target.checked)} required />
            {t('admin.quickRegistration.agbAccepted')}
          </label>

          {error && <p style={{ color: 'var(--acf-ff8888,#ff8888)', fontSize: '0.82rem', margin: 0 }}>{error}</p>}

          <button type="submit" disabled={submitting}
            style={{ padding: '0.65rem', borderRadius: 8, fontSize: '0.9rem', fontWeight: 700, cursor: submitting ? 'default' : 'pointer', background: 'var(--ac-1a3a1a,#1a3a1a)', border: '1px solid var(--ac-3a7a3a,#3a7a3a)', color: 'var(--acf-88ff88,#88ff88)' }}>
            {submitting ? t('admin.quickRegistration.creating') : t('admin.quickRegistration.submit')}
          </button>
        </div>
      </form>
    </div>
  )
}
