import { useState, type Dispatch, type SetStateAction } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { Event } from '../../types'
import { InfoButton } from '../../components/admin/InfoModal'
import { Block, Check, Money, PerCategoryModal, PerCategorySummary, Radio } from './CheckInSection'
import { DiscountOptionsEditor } from './DiscountOptionsEditor'
import { PriceStagesEditor } from './PriceStagesEditor'
import { euro } from '../../utils/money'

export interface PaymentCategoryRow {
  id?: string
  _key?: string
  name: string
  price?: number
  paymentRecipientId?: string | null
  payPalRecipientId?: string | null
  noBankTransfer?: boolean
  noPayPal?: boolean
  lateFeeAmount?: number
}

// Auswahlwert "diese Zahlungsart für die Ticketart abschalten" in den Empfänger-Listen des Dialogs
const NONE = '__none'

const inputCls = "block w-full px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border"
const LATE_FEE_TRIGGERS = ['AfterDue', 'AfterDeadline', 'AtEventStart'] as const

const euroOrDash = (v: number | null | undefined) => v != null && v > 0 ? euro(v) : '–'

// Kachel "Beiträge/Zahlungen" im Event-Editor: Ticketpreise, Zielkonten, Zahlungsziel, Rabatt und Spätzahlerzuschläge.
// Was je Ticketart gilt, wird wie beim Check-In im Modal bearbeitet; die Kachel zeigt eine Zusammenfassung.
// show: abschaltbare Bereiche (Konfiguration oben im Editor); ausgeschaltete Blöcke fehlen hier.
export function PaymentsSection({
  form, setForm, categories, updateCategory, canEdit, canSetAccounts, perCategoryRecipients, setPerCategoryRecipients, recipients, payPalRecipients,
  show = { recipients: true, deadline: true, discounts: true, lateFee: true },
}: {
  form: Partial<Event>
  setForm: Dispatch<SetStateAction<Partial<Event>>>
  categories: PaymentCategoryRow[]
  updateCategory: (i: number, field: keyof PaymentCategoryRow, value: unknown) => void
  canEdit: boolean
  // Zielkonten wählen; ohne dieses Recht steht nur da, welche gelten
  canSetAccounts: boolean
  perCategoryRecipients: boolean
  setPerCategoryRecipients: (v: boolean) => void
  recipients: { id: string; name: string }[]
  payPalRecipients: { id: string; name: string; payPalMeName: string }[]
  show?: { recipients: boolean; deadline: boolean; discounts: boolean; lateFee: boolean }
}) {
  const { t } = useTranslation()
  const tp = (key: string) => t(`admin.paymentsConfig.${key}`)
  const set = (field: keyof Event, value: unknown) => setForm(f => ({ ...f, [field]: value }))
  const [modal, setModal] = useState<'recipients' | 'lateFee' | null>(null)

  const mode = form.paymentDeadlineMode ?? 'Days'
  const date = form.paymentDeadlineDate ? form.paymentDeadlineDate.slice(0, 10) : ''
  const setDate = (value: string, nextMode: string) => setForm(f => ({ ...f, paymentDeadlineDate: value || null, paymentDeadlineMode: nextMode }))
  const bankTransfer = form.allowBankTransfer ?? true
  const payPal = form.allowPayPal ?? false
  // Je Ticketart: Überweisungs-Empfänger und (wenn die Veranstaltung PayPal anbietet) PayPal-Empfänger.
  // Übersicht: Ticketart fett, darunter eingerückt je eine Zeile für die Zahlungsarten, die für sie gelten.
  const payPalPerCategory = payPal && payPalRecipients.length > 0
  const recipientSummary = categories.map(c => ({
    name: c.name || tp('unnamedCategory'),
    bank: bankTransfer && !(c.noBankTransfer && payPalPerCategory)
      ? recipients.find(r => r.id === c.paymentRecipientId)?.name ?? tp('recipientDefaultShort') : null,
    payPal: payPalPerCategory && !(c.noPayPal && bankTransfer)
      ? payPalRecipients.find(r => r.id === c.payPalRecipientId)?.name ?? tp('payPalRecipientEventShort') : null,
  }))
  const recipientColumns = [...(bankTransfer ? [tp('recipientBankColumn')] : []), ...(payPalPerCategory ? [tp('recipientPayPalColumn')] : [])]
  // Zahlungskonzept: Preisstaffel ersetzt Zahlungsziel und Spätzahlerzuschlag dieser Veranstaltung
  const stages = form.paymentPolicy === 'Stages'

  return (
    <div className="grid gap-4" style={{ gridTemplateColumns: 'repeat(auto-fit, minmax(min(300px, 100%), 1fr))' }}>
      <Block title={tp('pricesTitle')}>
        {categories.length === 0 && <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] m-0">{tp('noCategories')}</p>}
        <div className="grid gap-2 items-center" style={{ gridTemplateColumns: 'minmax(100px, 1fr) 120px' }}>
          {categories.map((c, i) => (
            <PriceRow key={i} name={c.name || tp('unnamedCategory')} value={c.price} disabled={!canEdit}
              onChange={v => updateCategory(i, 'price', v)} />
          ))}
        </div>
      </Block>

      <Block title={tp('methodsTitle')}>
        <div className="flex flex-col gap-1 mb-2">
          {/* Mindestens eine Zahlungsart: die letzte lässt sich nicht abwählen */}
          <Check checked={bankTransfer} onChange={v => set('allowBankTransfer', v)} disabled={!canEdit || (bankTransfer && !payPal)}>{tp('methodBankTransfer')}</Check>
          <Check checked={payPal} onChange={v => set('allowPayPal', v)} disabled={!canEdit || (payPal && !bankTransfer)}>{tp('methodPayPal')}</Check>
        </div>
        {canSetAccounts && payPal && (payPalRecipients.length === 0 ? (
          <p className="text-[0.78rem] text-[color:var(--acf-c9a227,#c9a227)] m-0">{tp('payPalNoRecipients')}</p>
        ) : (
          <label className="block text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)]">
            {tp('payPalRecipient')}
            <select aria-label={tp('payPalRecipient')} value={form.payPalRecipientId ?? ''} onChange={e => set('payPalRecipientId', e.target.value || null)}
              className={`${inputCls} mt-1`} disabled={!canEdit}>
              <option value="">{tp('payPalRecipientFirst')}</option>
              {payPalRecipients.map(r => <option key={r.id} value={r.id}>{r.name} (paypal.me/{r.payPalMeName})</option>)}
            </select>
          </label>
        ))}
        <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] mt-2 mb-0">{tp('methodsHint')}</p>
      </Block>

      {!canSetAccounts && form.id && (
      <Block title={tp('recipientsTitle')}>
        <CurrentAccounts eventId={form.id} />
      </Block>
      )}
      {canSetAccounts && show.recipients && (
      <Block title={tp('recipientsTitle')}>
        <div className="flex flex-col gap-1 mb-2">
          <Radio checked={!perCategoryRecipients} onChange={() => setPerCategoryRecipients(false)} disabled={!canEdit}>{tp('recipientsAll')}</Radio>
          <Radio checked={perCategoryRecipients} onChange={() => { setPerCategoryRecipients(true); setModal('recipients') }} disabled={!canEdit}>{tp('recipientsPerCategory')}</Radio>
        </div>
        {perCategoryRecipients ? (
          <div className="mt-3" data-recipient-summary>
            <div className="rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-0b0b0b,#0b0b0b)] px-3 py-2 overflow-y-auto flex flex-col gap-2" style={{ maxHeight: '13rem' }}>
              {recipientSummary.length === 0
                ? <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] m-0">{tp('noCategories')}</p>
                : recipientSummary.map((s, i) => (
                  <div key={i} className="text-[0.82rem] leading-[1.45rem] min-w-0">
                    <div className="font-semibold text-[color:var(--acf-dddddd,#dddddd)] break-words">{s.name}</div>
                    {s.bank && <div className="pl-4 text-[color:var(--acf-bbbbbb,#bbbbbb)] break-words"><span className="text-[color:var(--acf-777777,#777777)]">{tp('summaryBank')}:</span> {s.bank}</div>}
                    {s.payPal && <div className="pl-4 text-[color:var(--acf-bbbbbb,#bbbbbb)] break-words"><span className="text-[color:var(--acf-777777,#777777)]">{tp('summaryPayPal')}:</span> {s.payPal}</div>}
                  </div>
                ))}
            </div>
            {/* Zahlungsaufforderungen rechnen die ganze Buchung ab (Ticket, Zusatz- und Nachbuchungen) an den Empfänger der Ticketart */}
            <p className="text-[0.78rem] text-[color:var(--acf-888888,#888888)] mt-2 mb-0" data-recipient-addon-hint>{tp('recipientsAddonHint')}</p>
            {canEdit && (
              <button type="button" onClick={() => setModal('recipients')}
                className="mt-2 px-3 py-1 bg-[color:var(--ac-222222,#222222)] text-[color:var(--acf-cccccc,#cccccc)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded text-[0.8rem] cursor-pointer">
                {tp('edit')}
              </button>
            )}
          </div>
        ) : (
          <select aria-label={tp('recipientsAll')} value={form.paymentRecipientId ?? ''} onChange={e => set('paymentRecipientId', e.target.value || null)}
            className={inputCls} disabled={!canEdit}>
            <option value="">{t('admin.eventDetail.defaultPaymentRecipientOption')}</option>
            {recipients.map(r => <option key={r.id} value={r.id}>{r.name}</option>)}
          </select>
        )}
      </Block>
      )}

      {/* Zahlungskonzept: klassisch (Zahlungsziel + Spätzahlerzuschlag) oder Preisstaffel nach Zahlungseingang */}
      <div style={{ gridColumn: '1 / -1' }} data-payment-policy>
        <Block title={tp('policyTitle')}>
          <div className="flex flex-col gap-1 mb-2">
            <Radio checked={!stages} onChange={() => set('paymentPolicy', 'Deadline')} disabled={!canEdit}>{tp('policyDeadline')}</Radio>
            <Radio checked={stages} onChange={() => set('paymentPolicy', 'Stages')} disabled={!canEdit}>{tp('policyStages')}</Radio>
          </div>
          <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] mt-1 mb-0">{tp(stages ? 'policyStagesHint' : 'policyDeadlineHint')}</p>
          {stages && (
            <div className="mt-4">
              <PriceStagesEditor eventId={form.id} eventStart={form.startDate} rows={form.priceStageRows ?? []}
                onChange={rows => setForm(f => ({ ...f, priceStageRows: rows }))} categories={categories} canEdit={canEdit}
                reminderMode={form.stageReminderMode ?? 'Off'} reminderDays={form.stageReminderDays ?? 7}
                onReminder={(m, d) => setForm(f => ({ ...f, stageReminderMode: m, stageReminderDays: d }))} />
            </div>
          )}
        </Block>
      </div>

      {show.deadline && stages && (
      <Block title={tp('deadlineTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-888888,#888888)] m-0" data-deadline-off>{tp('deadlineOffByStages')}</p>
      </Block>
      )}
      {show.deadline && !stages && (
      <Block title={tp('deadlineTitle')}>
        <div className="flex flex-col gap-1 mb-3">
          <Radio checked={mode !== 'Date'} onChange={() => set('paymentDeadlineMode', date ? 'Both' : 'Days')} disabled={!canEdit}>{tp('deadlineSpan')}</Radio>
          <Radio checked={mode === 'Date'} onChange={() => set('paymentDeadlineMode', 'Date')} disabled={!canEdit}>{tp('deadlineLatest')}</Radio>
        </div>
        {mode !== 'Date' && (
          <label className="flex items-center justify-between gap-2 text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] mb-2">
            {tp('deadlineDays')}
            <input type="number" min={0} step={1} aria-label={tp('deadlineDays')} value={form.paymentDeadlineDays ?? ''}
              onChange={e => set('paymentDeadlineDays', e.target.value === '' ? null : +e.target.value)}
              placeholder={tp('deadlineDaysPlaceholder')} className={inputCls} style={{ width: 150 }} disabled={!canEdit} />
          </label>
        )}
        <label className="flex items-center justify-between gap-2 text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] mb-2">
          {mode === 'Date' ? tp('deadlineDate') : tp('deadlineDateOptional')}
          <input type="date" aria-label={tp('deadlineDate')} value={date}
            onChange={e => setDate(e.target.value, mode === 'Date' ? 'Date' : e.target.value ? 'Both' : 'Days')}
            className={inputCls} style={{ width: 150 }} disabled={!canEdit} />
        </label>
        {mode === 'Both' && (
          <Check checked={form.paymentDeadlineAlwaysShowDate ?? false} onChange={v => set('paymentDeadlineAlwaysShowDate', v)} disabled={!canEdit}>
            {tp('deadlineAlwaysShow')}
          </Check>
        )}
        <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] mt-2 mb-0">{tp(`deadlineHint${mode}`)}</p>
      </Block>
      )}

      {show.discounts && (
      <Block title={tp('discountTitle')}>
        <DiscountOptionsEditor rows={form.discountRows ?? []} onChange={rows => setForm(f => ({ ...f, discountRows: rows }))}
          categories={categories} canEdit={canEdit} eventId={form.id} />
      </Block>
      )}

      {/* An/aus steht oben unter Konfiguration (Spätzahlerzuschläge) */}
      {show.lateFee && stages && (
      <Block title={tp('lateFeeTitle')}>
        <p className="text-[0.82rem] text-[color:var(--acf-888888,#888888)] m-0" data-latefee-off>{tp('lateFeeOffByStages')}</p>
      </Block>
      )}
      {show.lateFee && !stages && (
      <Block title={tp('lateFeeTitle')}>
        {form.lateFeeEnabled && (
          <>
            <div data-info-anchor className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] mb-3">
              <div className="flex items-center gap-2">
                <span>{tp('lateFeeTrigger')}</span>
                <InfoButton title={tp('lateFeeInfoTitle')}><LateFeeInfo /></InfoButton>
              </div>
              <select aria-label={tp('lateFeeTrigger')} value={form.lateFeeTrigger ?? 'AfterDue'} onChange={e => set('lateFeeTrigger', e.target.value)}
                className={`${inputCls} mt-1`} disabled={!canEdit}>
                {LATE_FEE_TRIGGERS.map(v => (
                  <option key={v} value={v} disabled={v === 'AfterDeadline' && (mode === 'Days' || !show.deadline)}>{tp(`lateFee${v}`)}</option>
                ))}
              </select>
            </div>
            <div className="flex flex-col gap-1 mb-2">
              <Radio checked={!form.lateFeePerCategory} onChange={() => set('lateFeePerCategory', false)} disabled={!canEdit}>{tp('scopeAll')}</Radio>
              <Radio checked={!!form.lateFeePerCategory} onChange={() => { set('lateFeePerCategory', true); setModal('lateFee') }} disabled={!canEdit}>{tp('scopePerCategory')}</Radio>
            </div>
            {form.lateFeePerCategory ? (
              <PerCategorySummary
                rows={categories.filter(c => (c.lateFeeAmount ?? 0) > 0).map(c => [c.name, euroOrDash(c.lateFeeAmount)] as [string, string])}
                empty={tp('noAmounts')} editLabel={tp('edit')} onEdit={canEdit ? () => setModal('lateFee') : undefined} />
            ) : (
              <Money value={form.lateFeeAmount ?? undefined} onChange={v => set('lateFeeAmount', v ?? null)} disabled={!canEdit} />
            )}
            <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] mt-2 mb-0">{tp('lateFeeHint')}</p>
          </>
        )}
      </Block>
      )}

      {modal === 'recipients' && (
        <PerCategoryModal title={tp('recipientsPerCategory')} hint={`${tp(payPalPerCategory ? 'recipientsModalHintPayPal' : 'recipientsModalHint')} ${tp('recipientsAddonHint')}`}
          onClose={() => setModal(null)} columns={recipientColumns} width={recipientColumns.length > 1 ? 740 : 480}
          gridTemplate={`minmax(100px, 1fr)${' minmax(160px, 1fr)'.repeat(recipientColumns.length)}`}>
          {categories.map((c, i) => (
            <RowCells key={i} name={c.name || tp('unnamedCategory')}>
              {bankTransfer && (
                <select aria-label={`${tp('recipientBankColumn')} ${c.name}`} value={c.noBankTransfer && payPalPerCategory ? NONE : c.paymentRecipientId ?? ''}
                  onChange={e => {
                    updateCategory(i, 'noBankTransfer', e.target.value === NONE)
                    if (e.target.value !== NONE) updateCategory(i, 'paymentRecipientId', e.target.value || null)
                  }} className={inputCls} disabled={!canEdit}>
                  <option value="">{t('admin.eventDetail.defaultPaymentRecipientOption')}</option>
                  {/* "Nur PayPal" geht nur, wenn die Veranstaltung PayPal anbietet und die Ticketart PayPal nicht abgeschaltet hat */}
                  {payPalPerCategory && <option value={NONE} disabled={!!c.noPayPal}>{tp('noBankTransfer')}</option>}
                  {recipients.map(r => <option key={r.id} value={r.id}>{r.name}</option>)}
                </select>
              )}
              {payPalPerCategory && (
                <select aria-label={`${tp('recipientPayPalColumn')} ${c.name}`} value={c.noPayPal && bankTransfer ? NONE : c.payPalRecipientId ?? ''}
                  onChange={e => {
                    updateCategory(i, 'noPayPal', e.target.value === NONE)
                    if (e.target.value !== NONE) updateCategory(i, 'payPalRecipientId', e.target.value || null)
                  }} className={inputCls} disabled={!canEdit}>
                  <option value="">{tp('payPalRecipientEvent')}</option>
                  {bankTransfer && <option value={NONE} disabled={!!c.noBankTransfer}>{tp('noPayPal')}</option>}
                  {payPalRecipients.map(r => <option key={r.id} value={r.id} title={`paypal.me/${r.payPalMeName}`}>{r.name}</option>)}
                </select>
              )}
            </RowCells>
          ))}
        </PerCategoryModal>
      )}
      {modal === 'lateFee' && (
        <PerCategoryModal title={tp('lateFeeTitle')} hint={tp('lateFeeModalHint')} onClose={() => setModal(null)}>
          {categories.map((c, i) => (
            <RowCells key={i} name={c.name || tp('unnamedCategory')}>
              <Money value={c.lateFeeAmount} onChange={v => updateCategory(i, 'lateFeeAmount', v)} disabled={!canEdit} />
            </RowCells>
          ))}
        </PerCategoryModal>
      )}
    </div>
  )
}

// Welche Konten gelten, für alle ohne das Recht, sie zu ändern
function CurrentAccounts({ eventId }: { eventId: string }) {
  const { t } = useTranslation()
  const tp = (key: string) => t(`admin.paymentsConfig.${key}`)
  const { data } = useQuery({
    queryKey: ['event-payment-accounts', eventId],
    queryFn: () => apiClient.get<{ categoryId: string; name: string; bank: string | null; payPal: string | null }[]>(
      `/admin/events/${eventId}/payment-accounts`).then(r => r.data),
    retry: false,
    // Die Ticketarten speichern sich nebenbei; beim nächsten Öffnen der Seite frisch laden
    staleTime: 0,
  })
  return (
    <div data-testid="current-accounts">
      <div className="flex flex-col gap-2">
        {data?.map(c => (
          <div key={c.categoryId} className="text-[0.82rem] leading-[1.45rem] min-w-0">
            <div className="font-semibold text-[color:var(--acf-dddddd,#dddddd)] break-words">{c.name || tp('unnamedCategory')}</div>
            {c.bank && <div className="pl-4 text-[color:var(--acf-bbbbbb,#bbbbbb)] break-words"><span className="text-[color:var(--acf-777777,#777777)]">{tp('summaryBank')}:</span> {c.bank}</div>}
            {c.payPal && <div className="pl-4 text-[color:var(--acf-bbbbbb,#bbbbbb)] break-words"><span className="text-[color:var(--acf-777777,#777777)]">{tp('summaryPayPal')}:</span> paypal.me/{c.payPal}</div>}
            {!c.bank && !c.payPal && <div className="pl-4 text-[color:var(--acf-c9a227,#c9a227)]">{tp('accountsNone')}</div>}
          </div>
        ))}
      </div>
      <p className="text-[0.78rem] text-[color:var(--acf-888888,#888888)] mt-2 mb-0">{tp('accountsLocked')}</p>
    </div>
  )
}

function LateFeeInfo() {
  const { t } = useTranslation()
  const tp = (key: string) => t(`admin.paymentsConfig.${key}`)
  const rows = t('admin.paymentsConfig.lateFeeInfoRows', { returnObjects: true }) as string[][]
  const notes = t('admin.paymentsConfig.lateFeeInfoNotes', { returnObjects: true }) as string[]
  return (
    <>
      <p className="m-0">{tp('lateFeeInfoIntro')}</p>
      <div>
        <p className="m-0 mb-1 text-[color:var(--acf-999999,#999999)]">{tp('lateFeeInfoExample')}</p>
        <table className="w-full border-collapse">
          <thead>
            <tr className="text-left text-[color:var(--acf-888888,#888888)]">
              <th className="font-normal pr-3 pb-1 align-bottom">{tp('lateFeeInfoRegistered')}</th>
              <th className="font-normal pr-3 pb-1 align-bottom">{tp('lateFeeInfoDue')}</th>
              <th className="font-normal pb-1 align-bottom whitespace-nowrap">{tp('lateFeeInfoFeeFrom')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map(([registered, due, feeFrom]) => (
              <tr key={registered} className="border-t border-[color:var(--ac-333333,#333333)] align-top">
                <td className="pr-3 py-1 whitespace-nowrap">{registered}</td>
                <td className="pr-3 py-1">{due}</td>
                <td className="py-1 whitespace-nowrap">{feeFrom}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <ul className="m-0 pl-4 flex flex-col gap-1 list-disc">
        {notes.map(note => <li key={note}>{note}</li>)}
      </ul>
    </>
  )
}

function PriceRow({ name, value, onChange, disabled }: { name: string; value: number | undefined; onChange: (v: number | undefined) => void; disabled: boolean }) {
  return (
    <>
      <span className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] min-w-0 break-words">{name}</span>
      <Money value={value} onChange={onChange} disabled={disabled} />
    </>
  )
}

function RowCells({ name, children }: { name: string; children: React.ReactNode }) {
  return (
    <>
      <span className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] truncate max-md:whitespace-normal max-md:break-words">{name}</span>
      {children}
    </>
  )
}
