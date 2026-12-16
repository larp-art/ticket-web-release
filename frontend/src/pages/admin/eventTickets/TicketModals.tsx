import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { errorText } from '../../../utils/errorText'
import Modal, { modalButtonClass } from '../../../components/ui/Modal'
import { useTickets } from './ticketsContext'
import { useOnActionError } from './useTicketMutations'

/** Rückfrage vor dem Löschen einer Anmeldung, wahlweise mit Mail an die Person */
export function DeleteRegistrationModal({ registrationId, onClose, onDeleted }: {
  registrationId: string
  onClose: () => void
  onDeleted: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { slug, data } = useTickets()
  const onActionError = useOnActionError(slug)
  const [withEmail, setWithEmail] = useState(false)
  const reg = data.registrations.find(r => r.id === registrationId)
  const deleteMutation = useMutation({
    onError: onActionError,
    mutationFn: ({ id, sendEmail }: { id: string; sendEmail: boolean }) =>
      apiClient.delete(`/events/${slug}/registrations/${id}?sendEmail=${sendEmail}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      onDeleted()
    },
  })

  return (
    <Modal onClose={onClose} title={t('admin.eventTickets.deleteConfirmTitle')} size="sm"
      footer={<>
        <button onClick={onClose} className={modalButtonClass('secondary')}>
          {t('admin.eventTickets.cancel')}
        </button>
        <button disabled={deleteMutation.isPending} className={modalButtonClass('danger')}
          onClick={() => deleteMutation.mutate({ id: registrationId, sendEmail: withEmail })}>
          {deleteMutation.isPending ? t('admin.eventTickets.deleting') : t('admin.eventTickets.deletePermanently')}
        </button>
      </>}>
      <p className="text-[length:0.85rem] text-fg-soft mb-[16px]">
        {reg ? `${reg.firstName} ${reg.lastName} — ${data.categories[reg.participantCategoryId] ?? ''}` : ''}
      </p>
      <p className="text-[length:0.82rem] text-fg-muted mb-[20px]">
        {t('admin.eventTickets.deleteWarning')}
      </p>
      <label className="flex items-center gap-[8px] text-[length:0.85rem] text-fg-normal cursor-pointer">
        <input type="checkbox" checked={withEmail} onChange={e => setWithEmail(e.target.checked)} />
        {t('admin.eventTickets.sendEmailToParticipant')}
      </label>
    </Modal>
  )
}

/** Test-Zahlungsaufforderung einer Anmeldung an eine beliebige Adresse (nur Admin-Rollen) */
export function TestPaymentModal({ registrationId, onClose }: { registrationId: string; onClose: () => void }) {
  const { t } = useTranslation()
  const { slug } = useTickets()
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const testPayment = useMutation({
    mutationFn: (to: string) =>
      apiClient.post(`/events/${slug}/registrations/${registrationId}/test-payment-request`, { email: to }),
    onSuccess: () => {
      setSent(true)
      setError(null)
      setTimeout(onClose, 2500)
    },
    onError: (err: unknown) => setError(errorText(err) ?? t('admin.eventTickets.sendFailed')),
  })
  const send = () => { if (email) testPayment.mutate(email) }

  return (
    <Modal onClose={onClose} title={t('admin.eventTickets.testPaymentRequestTitle')} size="sm"
      footer={<>
        <button onClick={onClose} className={modalButtonClass('secondary')}>
          {t('admin.eventTickets.cancel')}
        </button>
        <button onClick={send} disabled={!email || testPayment.isPending} className={modalButtonClass('primary')}>
          {testPayment.isPending ? t('admin.eventTickets.sending') : t('admin.eventTickets.sendTestMail')}
        </button>
      </>}>
      <p className="mt-0 mx-0 mb-[18px] text-fg-muted text-[length:0.82rem]">
        {t('admin.eventTickets.testPaymentRequestHint')}
      </p>
      <label className="block text-fg-muted text-[length:0.78rem] mb-[6px]">
        {t('admin.eventTickets.targetEmailLabel')}
      </label>
      <input
        autoFocus
        type="email"
        value={email}
        onChange={e => setEmail(e.target.value)}
        onKeyDown={e => { if (e.key === 'Enter') send() }}
        placeholder={t('admin.eventTickets.testPayEmailPlaceholder')}
        className="block w-full box-border py-[8px] px-[12px] bg-ac-bg! border! border-ac-line-strong! rounded-[6px] text-fg-strong! text-[length:0.9rem]! mb-[16px]"
      />
      {sent && <p className="text-fg-success text-[length:0.82rem] mt-0 mx-0 mb-[12px]">{t('admin.eventTickets.testMailQueued')}</p>}
      {error && <p className="text-fg-danger text-[length:0.82rem] mt-0 mx-0 mb-[12px]">{error}</p>}
    </Modal>
  )
}

/** Bild in voller Größe (Charakterbild, Bewerbungsbild); Klick daneben oder × schließt */
export function ImageLightbox({ url, onClose }: { url: string; onClose: () => void }) {
  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-[color:rgba(0,0,0,0.85)]"
      onClick={onClose}>
      <img src={url} alt=""
        className="max-w-[90vw] max-h-[90vh] rounded-lg shadow-2xl object-contain"
        onClick={e => e.stopPropagation()} />
      <button
        onClick={onClose}
        className="absolute top-4 right-6 text-white text-[2rem] leading-none bg-transparent border-0 cursor-pointer opacity-70 hover:opacity-100
          max-md:top-2 max-md:right-2 max-md:w-11 max-md:h-11 max-md:rounded-full max-md:bg-black/50">
        ×
      </button>
    </div>
  )
}
