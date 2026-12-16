import { Fragment, useState, type Dispatch, type ReactNode, type SetStateAction } from 'react'
import { blockMinus, nonNegative } from '../../utils/nonNegative'
import { useTranslation } from 'react-i18next'
import Modal from '../../components/ui/Modal'
import type { Event } from '../../types'
import { amount, euro } from '../../utils/money'

export type SurchargeScope = 'none' | 'perEvent' | 'perCategory'

interface CheckInCategoryRow {
  id?: string
  name: string
  onSitePaymentSurchargeAmount?: number
  depositAmount?: number
}

const inputCls = "block w-full px-[0.6rem] py-[0.5rem] bg-ac-bg border border-ac-line-strong rounded text-fg-strong text-sm box-border"
const TICKET_CODE_FORMATS = ['Number', 'Qr', 'Barcode', 'QrAndBarcode'] as const

// Kachel "Check-In" im Event-Editor: alles, was den Einlass betrifft, an einer Stelle —
// Ticketkennung, Barzahlerzuschlag, Kaution und was das Check-In-Personal darf.
// Zuschlag und Kaution bleiben im Datenmodell an der Ticketart; hier werden sie nur gebündelt bearbeitet.
export function CheckInSection({
  form, setForm, categories, canEdit, showSurcharge,
  surchargeScope, setSurchargeScope, eventSurchargeAmount, setEventSurchargeAmount,
  updateCategorySurcharge, updateCategoryDeposit,
}: {
  form: Partial<Event>
  setForm: Dispatch<SetStateAction<Partial<Event>>>
  categories: CheckInCategoryRow[]
  canEdit: boolean
  showSurcharge: boolean
  surchargeScope: SurchargeScope
  setSurchargeScope: (s: SurchargeScope) => void
  eventSurchargeAmount: number | undefined
  setEventSurchargeAmount: (a: number | undefined) => void
  updateCategorySurcharge: (i: number, amount: number | undefined) => void
  updateCategoryDeposit: (i: number, amount: number | undefined) => void
}) {
  const { t } = useTranslation()
  const set = (field: keyof Event, value: unknown) => setForm(f => ({ ...f, [field]: value }))
  const format = form.ticketCodeFormat ?? 'Number'
  const perCategorySurcharge = showSurcharge && surchargeScope === 'perCategory'
  // Beträge je Ticketart werden im Modal bearbeitet; die Kachel zeigt nur eine Zusammenfassung
  const [modal, setModal] = useState<'surcharge' | 'deposit' | null>(null)

  return (
    <div className="grid gap-4 grid-cols-[repeat(auto-fit,minmax(min(300px,100%),1fr))]">
      <Block title={t('admin.checkInConfig.ticketCodeTitle')}>
        <select value={format} onChange={e => set('ticketCodeFormat', e.target.value)} className={inputCls} disabled={!canEdit}>
          {TICKET_CODE_FORMATS.map(f => <option key={f} value={f}>{t(`admin.checkInConfig.ticketCodeFormats.${f}`)}</option>)}
        </select>
        <p className="text-[0.78rem] text-fg-subtle mt-2 mb-3">{t('admin.checkInConfig.ticketCodeHint')}</p>
        {format !== 'Number' && (
          <div className="flex flex-col gap-1">
            <Radio checked={!form.ticketCodeInEmail} onChange={() => set('ticketCodeInEmail', false)} disabled={!canEdit}>
              {t('admin.checkInConfig.ticketCodePortalOnly')}
            </Radio>
            <Radio checked={!!form.ticketCodeInEmail} onChange={() => set('ticketCodeInEmail', true)} disabled={!canEdit}>
              {t('admin.checkInConfig.ticketCodeEmail')}
            </Radio>
          </div>
        )}
      </Block>

      <Block title={t('admin.checkInConfig.staffTitle')}>
        <p className="text-[0.78rem] text-fg-subtle mb-2">{t('admin.checkInConfig.extraPermissionsHint')}</p>
        <Check checked={form.checkInCanCreateTickets ?? true} onChange={v => set('checkInCanCreateTickets', v)} disabled={!canEdit}>
          {t('admin.checkInConfig.canCreateTickets')}
        </Check>
        <Check checked={form.checkInCanEditTickets ?? true} onChange={v => set('checkInCanEditTickets', v)} disabled={!canEdit}>
          {t('admin.checkInConfig.canEditTickets')}
        </Check>
      </Block>

      <Block title={t('admin.checkInConfig.mapTitle')}>
        <p className="text-[0.78rem] text-fg-subtle mb-2">{t('admin.checkInConfig.mapHint')}</p>
        <Check checked={form.checkInMapWeb ?? false} onChange={v => set('checkInMapWeb', v)} disabled={!canEdit}>
          {t('admin.checkInConfig.mapWeb')}
        </Check>
        <Check checked={form.checkInMapApp ?? false} onChange={v => set('checkInMapApp', v)} disabled={!canEdit}>
          {t('admin.checkInConfig.mapApp')}
        </Check>
      </Block>

      {showSurcharge && (
        <Block title={t('admin.eventDetail.cashSurcharge')}>
          <div className="flex flex-wrap items-center gap-2">
            <select value={surchargeScope}
              onChange={e => {
                const scope = e.target.value as SurchargeScope
                setSurchargeScope(scope)
                if (scope === 'perCategory' && categories.length > 0) setModal('surcharge')
              }}
              className={`${inputCls} max-md:w-full! w-[200px]!`} disabled={!canEdit}>
              <option value="none">{t('admin.eventDetail.noSurcharge')}</option>
              <option value="perEvent">{t('admin.eventDetail.surchargeForAll')}</option>
              <option value="perCategory">{t('admin.eventDetail.surchargePerCategory')}</option>
            </select>
            {surchargeScope === 'perEvent' && (
              <Money value={eventSurchargeAmount} onChange={setEventSurchargeAmount} disabled={!canEdit} />
            )}
          </div>
          {perCategorySurcharge && (
            <PerCategorySummary
              rows={categories.map(c => [c.name || t('admin.checkInConfig.unnamed'), money(c.onSitePaymentSurchargeAmount) ?? t('admin.checkInConfig.noAmount')])}
              empty={t('admin.checkInConfig.noCategories')}
              editLabel={t('admin.checkInConfig.surchargeEdit')}
              onEdit={categories.length > 0 ? () => setModal('surcharge') : undefined} />
          )}
          <p className="text-[0.78rem] text-fg-subtle mt-2">{t('admin.checkInConfig.surchargeHint')}</p>
        </Block>
      )}

      <Block title={t('admin.checkInConfig.depositTitle')}>
        <Check checked={form.hasDeposit ?? false} onChange={v => set('hasDeposit', v)} disabled={!canEdit}>
          {t('admin.checkInConfig.enableDeposit')}
        </Check>
        {form.hasDeposit && (
          <div className="mt-2">
            <span className="block text-[0.8rem] text-fg-muted mb-1">{t('admin.checkInConfig.uniformDeposit')}</span>
            <Money value={form.uniformDepositAmount ?? undefined} onChange={v => set('uniformDepositAmount', v ?? null)} disabled={!canEdit} />
            <p className="text-[0.78rem] text-fg-subtle mt-1">{t('admin.checkInConfig.uniformDepositHint')}</p>
            <PerCategorySummary
              rows={categories.map(c => [c.name || t('admin.checkInConfig.unnamed'),
                money(c.depositAmount) ?? t('admin.checkInConfig.depositUniformShort', { amount: money(form.uniformDepositAmount ?? 0) })])}
              empty={t('admin.checkInConfig.noCategories')}
              editLabel={t('admin.checkInConfig.depositEdit')}
              onEdit={categories.length > 0 ? () => setModal('deposit') : undefined} />
          </div>
        )}
      </Block>

      {modal === 'surcharge' && (
        <PerCategoryModal title={t('admin.checkInConfig.surchargeModalTitle')} hint={t('admin.checkInConfig.surchargeHint')}
          onClose={() => setModal(null)}>
          {categories.map((c, i) => (
            <Fragment key={c.id ?? i}>
              <span className="text-[0.88rem] text-fg-normal">{c.name || t('admin.checkInConfig.unnamed')}</span>
              <Money value={c.onSitePaymentSurchargeAmount} onChange={v => updateCategorySurcharge(i, v)} disabled={!canEdit} />
            </Fragment>
          ))}
        </PerCategoryModal>
      )}
      {modal === 'deposit' && (
        <PerCategoryModal title={t('admin.checkInConfig.depositModalTitle')} hint={t('admin.checkInConfig.perCategoryDeposit')}
          onClose={() => setModal(null)}>
          {categories.map((c, i) => (
            <Fragment key={c.id ?? i}>
              <span className="text-[0.88rem] text-fg-normal">{c.name || t('admin.checkInConfig.unnamed')}</span>
              <Money value={c.depositAmount} onChange={v => updateCategoryDeposit(i, v)} disabled={!canEdit}
                placeholder={form.uniformDepositAmount != null ? amount(form.uniformDepositAmount) : '0'} />
            </Fragment>
          ))}
        </PerCategoryModal>
      )}
    </div>
  )
}

const money = (v: number | null | undefined) => v == null ? undefined : euro(v)

// Zusammenfassung der Beträge je Ticketart in der Kachel: höchstens vier Zeilen hoch, bei mehr scrollbar.
// Bearbeitet wird im Modal (PerCategoryModal).
export function PerCategorySummary({ rows, empty, editLabel, onEdit }: { rows: [string, string][]; empty: string; editLabel: string; onEdit?: () => void }) {
  return (
    <div className="mt-3">
      <div className="rounded border border-ac-line-soft bg-ac-bg px-3 py-1 overflow-y-auto max-h-[6.6rem]">
        {rows.length === 0
          ? <p className="text-[0.82rem] text-fg-subtle leading-[1.6rem] m-0">{empty}</p>
          : rows.map(([name, amount], i) => (
            <div key={i} className="flex justify-between gap-3 text-[0.82rem] leading-[1.6rem]">
              <span className="text-fg-normal truncate">{name}</span>
              <span className="text-fg-strong whitespace-nowrap">{amount}</span>
            </div>
          ))}
      </div>
      {onEdit && (
        <button type="button" onClick={onEdit}
          className="mt-2 px-3 py-1 bg-ac-overlay text-fg-normal border border-ac-line-mid rounded text-[0.8rem] cursor-pointer">
          {editLabel}
        </button>
      )}
    </div>
  )
}

export function PerCategoryModal({ title, hint, onClose, children, columns, gridTemplate, size = 'sm' }: { title: string; hint: string; onClose: () => void; children: ReactNode; columns?: string[]; gridTemplate?: string; size?: 'sm' | 'lg' }) {
  const { t } = useTranslation()
  return (
    <Modal onClose={onClose} title={title} size={size}
      footer={<button type="button" onClick={onClose}
        className="py-[6px] px-[20px] bg-ac-line-soft border border-ac-line-strong rounded-[8px] text-fg-normal cursor-pointer">
        {t('admin.checkInConfig.done')}
      </button>}>
      <div className="flex flex-col gap-[14px]">
        <p className="text-[0.8rem] text-fg-muted m-0">{hint}</p>
        <div className="grid gap-2 items-center" style={{ gridTemplateColumns: gridTemplate ?? 'minmax(140px, 1fr) 120px' }}>
          <span className="text-[0.75rem] text-fg-muted">{t('admin.checkInConfig.categoryColumn')}</span>
          {(columns ?? [t('admin.checkInConfig.amountColumn')]).map(c => <span key={c} className="text-[0.75rem] text-fg-muted">{c}</span>)}
          {children}
        </div>
      </div>
    </Modal>
  )
}

export function Block({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="rounded border border-ac-line-soft bg-ac-sunken p-4">
      <p className="text-[0.8rem] text-fg-soft font-semibold mb-3">{title}</p>
      {children}
    </div>
  )
}

export function Check({ checked, onChange, disabled, children }: { checked: boolean; onChange: (v: boolean) => void; disabled: boolean; children: ReactNode }) {
  return (
    <label className={`flex items-center gap-2 text-[0.88rem] text-fg-normal mb-1 ${disabled ? 'opacity-60' : 'cursor-pointer'}`}>
      <input type="checkbox" checked={checked} onChange={e => onChange(e.target.checked)} disabled={disabled} />
      {children}
    </label>
  )
}

export function Radio({ checked, onChange, disabled, children }: { checked: boolean; onChange: () => void; disabled: boolean; children: ReactNode }) {
  return (
    <label className={`flex items-center gap-2 text-[0.88rem] text-fg-normal ${disabled ? 'opacity-60' : 'cursor-pointer'}`}>
      <input type="radio" checked={checked} onChange={onChange} disabled={disabled} />
      {children}
    </label>
  )
}

export function Money({ value, onChange, disabled, placeholder = '0' }: { value: number | undefined; onChange: (v: number | undefined) => void; disabled: boolean; placeholder?: string }) {
  return (
    <div className="relative w-[120px]">
      <input type="number" min={0} placeholder={placeholder} value={value ?? ''} onKeyDown={blockMinus}
        onChange={e => onChange(nonNegative(e.target.value))}
        className={inputCls} style={{ paddingRight: '1.4rem' }} disabled={disabled} />
      <span className="absolute right-2 top-1/2 -translate-y-1/2 text-[0.8rem] text-fg-faint pointer-events-none select-none">€</span>
    </div>
  )
}
