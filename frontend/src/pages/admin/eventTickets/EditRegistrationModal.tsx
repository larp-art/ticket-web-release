import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { errorText } from '../../../utils/errorText'
import Modal, { modalButtonClass } from '../../../components/ui/Modal'
import { useDialogs } from '../../../components/ui/DialogProvider'
import type { EventRegistration, TicketsDiscountOption } from '../../../types/registration'
import { useTickets } from './ticketsContext'
import { fmt, registrationAddonIds } from './helpers'
import { sel, type EditForm } from './constants'

function formOf(reg: EventRegistration): EditForm {
  return {
    firstName: reg.firstName, lastName: reg.lastName, email: reg.email,
    address: reg.address, birthDate: reg.birthDate.slice(0, 10),
    participantCategoryId: reg.participantCategoryId, importantInfo: reg.importantInfo ?? '',
    categoryInfo: reg.categoryInfo ?? '',
    additionalBookingIds: registrationAddonIds(reg), characterName: reg.characterName ?? '',
    characterGroup: reg.characterGroup ?? '', characterDescription: reg.characterDescription ?? '',
    transferNote: reg.transferNote ?? '',
    keepDiscountIds: (reg.discounts ?? []).map(d => d.id),
    addDiscountOptionIds: [],
  }
}

/** Anmeldung bearbeiten; das Formular startet mit dem Stand beim Öffnen */
export function EditRegistrationModal({ registration, onClose }: { registration: EventRegistration; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { confirm } = useDialogs()
  const { slug, data, mutations } = useTickets()
  const [form, setForm] = useState<EditForm>(() => formOf(registration))
  const set = <K extends keyof EditForm>(key: K, value: EditForm[K]) => setForm(f => ({ ...f, [key]: value }))
  // Nachbuchungen und Rabatte immer nach dem aktuellen Stand der Liste
  const reg = data.registrations.find(r => r.id === registration.id)

  const editMutation = useMutation({
    mutationFn: (sent: EditForm) =>
      apiClient.put(`/events/${slug}/registrations/${registration.id}`, {
        ...sent,
        birthDate: new Date(sent.birthDate).toISOString(),
        transferNote: sent.transferNote || null,
      }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      onClose()
    },
  })

  const selfServiceAddons = reg?.selfServiceAddons ?? []
  // Rabatte nach Prüfung entfernen oder nachträglich gewähren (Beträge der Option für die gewählte Ticketart)
  const currentDiscounts = reg?.discounts ?? []
  const addableDiscounts = (data.discountOptions ?? [])
    .filter(o => !currentDiscounts.some(d => d.discountOptionId === o.id))
    .map(o => ({ o, amount: o.perCategory ? o.categoryAmounts[form.participantCategoryId] : o.amount }))
    .filter((x): x is { o: TicketsDiscountOption; amount: number } => x.amount != null && x.amount > 0)
  const discountLabel = (l: string) => l || t('admin.eventTickets.discountDefault')
  const toggle = (field: 'keepDiscountIds' | 'addDiscountOptionIds' | 'additionalBookingIds', id: string, on: boolean) =>
    setForm(f => ({ ...f, [field]: on ? [...f[field], id] : f[field].filter(x => x !== id) }))

  const textField = (key: 'firstName' | 'lastName' | 'email' | 'transferNote' | 'categoryInfo', label: string, extra?: { type?: string; placeholder?: string; className?: string }) => (
    <label className="flex flex-col gap-1">
      <span className="text-fg-muted">{label}</span>
      <input type={extra?.type} className={extra?.className ?? `${sel} w-full`} value={form[key]} placeholder={extra?.placeholder}
        onChange={e => set(key, e.target.value)} />
    </label>
  )
  const textArea = (key: 'address' | 'characterDescription' | 'importantInfo', label: string, className: string) => (
    <label className="flex flex-col gap-1">
      <span className="text-fg-muted">{label}</span>
      <textarea className={className} value={form[key]} onChange={e => set(key, e.target.value)} />
    </label>
  )

  return (
    <Modal onClose={onClose} title={t('admin.eventTickets.editRegistrationTitle')} size="lg"
      footer={<>
        <button onClick={onClose} className={modalButtonClass('secondary')}>
          {t('admin.eventTickets.cancel')}
        </button>
        <button onClick={() => editMutation.mutate(form)} disabled={editMutation.isPending} className={modalButtonClass('primary')}>
          {editMutation.isPending ? t('admin.eventTickets.saving') : t('admin.eventTickets.save')}
        </button>
        {editMutation.isError && (
          <p className="basis-full m-0 text-fg-danger-strong text-[0.82rem] text-right" role="alert">{errorText(editMutation.error) ?? t('admin.eventTickets.saveFailed')}</p>
        )}
      </>}>
      <div className="flex flex-col gap-4 text-[0.88rem]">
        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
          {textField('firstName', t('admin.eventTickets.firstName'))}
          {textField('lastName', t('admin.eventTickets.lastName'))}
        </div>
        {textField('email', t('admin.eventTickets.email'), { type: 'email' })}
        {textArea('address', t('admin.eventTickets.address'), `${sel} w-full min-h-[70px]! resize-y!`)}
        <label className="flex flex-col gap-1 w-[fit-content]">
          <span className="text-fg-muted">{t('admin.eventTickets.birthDate')}</span>
          <input type="date" className={sel} value={form.birthDate} onChange={e => set('birthDate', e.target.value)} />
        </label>
        <label className="flex flex-col gap-1">
          <span className="text-fg-muted">{t('admin.eventTickets.ticketCategory')}</span>
          <select className={`${sel} w-full`} value={form.participantCategoryId} onChange={e => set('participantCategoryId', e.target.value)}>
            {Object.entries(data.categories).map(([id, name]) => (
              <option key={id} value={id}>{name}</option>
            ))}
          </select>
        </label>
        {selfServiceAddons.length > 0 && (
          <div className="flex flex-col gap-1">
            <span className="text-fg-muted">{t('admin.eventTickets.rebookedAddonsLabel')}</span>
            <div className="flex flex-col gap-1 pl-1">
              {selfServiceAddons.map(sa => (
                <div key={sa.additionalBookingId} className="flex items-center gap-2 text-[0.85rem]">
                  <span className="text-fg-strong">{data.additionalBookings[sa.additionalBookingId] ?? sa.additionalBookingId}</span>
                  {sa.status === 'Waitlisted'
                    ? <span className="text-[0.75rem] text-fg-attention">{t('admin.eventTickets.waitlistPosition', { position: sa.waitlistPosition })}</span>
                    : <span className="text-[0.75rem] text-fg-subtle">{t('admin.eventTickets.booked')}</span>}
                  <button
                    onClick={async () => {
                      if (await confirm({ message: t('admin.eventTickets.removeRebookingSimpleConfirm'), danger: true }))
                        void mutations.removeRebooking(registration.id, sa.additionalBookingId)
                    }}
                    className="[background:none] border-none text-fg-danger-deep cursor-pointer text-[length:0.75rem] p-0">
                    {t('admin.eventTickets.removeShort')}
                  </button>
                </div>
              ))}
            </div>
          </div>
        )}
        {(currentDiscounts.length > 0 || addableDiscounts.length > 0) && (
          <div className="flex flex-col gap-1" data-testid="edit-discounts">
            <span className="text-fg-muted">{t('admin.eventTickets.discountsLabel')}</span>
            {currentDiscounts.map(d => (
              <label key={d.id} className="flex items-start gap-2 cursor-pointer pl-1">
                <input type="checkbox" className="mt-1" checked={form.keepDiscountIds.includes(d.id)}
                  onChange={e => toggle('keepDiscountIds', d.id, e.target.checked)} />
                <span className="text-fg-strong">
                  {t('admin.eventTickets.discountEdit', { label: discountLabel(d.label), amount: fmt(d.amount) })}
                  {d.code && <span className="block text-[0.78rem] text-fg-soft">{t('admin.eventTickets.discountCode', { label: discountLabel(d.label), code: d.code })}</span>}
                  {d.reason && <span className="block text-[0.78rem] text-fg-soft whitespace-pre-wrap">{d.reason}</span>}
                </span>
              </label>
            ))}
            {addableDiscounts.map(({ o, amount }) => (
              <label key={o.id} className="flex items-center gap-2 cursor-pointer pl-1">
                <input type="checkbox" checked={form.addDiscountOptionIds.includes(o.id)}
                  onChange={e => toggle('addDiscountOptionIds', o.id, e.target.checked)} />
                <span className="text-fg-strong">{t('admin.eventTickets.discountEdit', { label: discountLabel(o.label), amount: fmt(amount) })}</span>
              </label>
            ))}
          </div>
        )}
        {Object.keys(data.additionalBookings).length > 0 && (
          <div className="flex flex-col gap-1">
            <span className="text-fg-muted">{t('admin.eventTickets.adminAddonsLabel')}</span>
            <div className="flex flex-col gap-1 pl-1">
              {Object.entries(data.additionalBookings).map(([id, name]) => {
                const cap = data.addonCapacities?.[id]
                const remaining = cap?.totalCapacity != null ? Math.max(0, cap.totalCapacity - cap.bookedCount) : null
                const isSoldOut = remaining === 0
                return (
                  <label key={id} className="flex items-center gap-2 cursor-pointer">
                    <input type="checkbox"
                      checked={form.additionalBookingIds.includes(id)}
                      onChange={e => toggle('additionalBookingIds', id, e.target.checked)} />
                    <span className="text-fg-strong">{name}</span>
                    {remaining !== null && (
                      isSoldOut
                        ? <span className="text-[0.75rem] text-fg-danger">{t('admin.eventTickets.soldOut')}</span>
                        : <span className="text-[0.75rem] text-fg-subtle">{t('admin.eventTickets.remaining', { count: remaining })}</span>
                    )}
                    {cap?.waitlistedCount != null && cap.waitlistedCount > 0 && (
                      <span className="text-[0.75rem] text-fg-attention">{t('admin.eventTickets.waitlistShort', { count: cap.waitlistedCount })}</span>
                    )}
                  </label>
                )
              })}
            </div>
          </div>
        )}
        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
          <label className="flex flex-col gap-1">
            <span className="text-fg-muted">{t('admin.eventTickets.detailCharacterName')}</span>
            <input className={`${sel} w-full`} value={form.characterName} onChange={e => set('characterName', e.target.value)} />
          </label>
          <label className="flex flex-col gap-1">
            <span className="text-fg-muted">{t('admin.eventTickets.characterGroup')}</span>
            <input className={`${sel} w-full`} list="assigned-groups" maxLength={120} value={form.characterGroup}
              onChange={e => set('characterGroup', e.target.value)} />
          </label>
        </div>
        {textArea('characterDescription', t('admin.eventTickets.characterDescription'), `${sel} w-full min-h-[90px]! resize-y!`)}
        {textField('transferNote', t('admin.eventTickets.detailTransferredTo'), { placeholder: t('admin.eventTickets.transferredToPlaceholder') })}
        {textArea('importantInfo', t('admin.eventTickets.importantInfoOt'), `${sel} w-full min-h-[60px]! resize-y!`)}
        {textField('categoryInfo', t('admin.eventTickets.categoryInfoLabel'), { className: sel })}
      </div>
    </Modal>
  )
}
