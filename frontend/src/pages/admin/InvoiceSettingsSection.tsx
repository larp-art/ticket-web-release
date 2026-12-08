import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { inpCls, btnCls } from './settingsShared'
import { Translatable } from '../../components/admin/LocalizedField'

// Rechnungen und Quittungen (SiteSettings.InvoiceSettingsJson, siehe InvoiceSettings im Backend)
interface InvoiceSettings {
  invoicesEnabled: boolean
  receiptsEnabled: boolean
  participantDownload: boolean
  issuerName: string | null
  issuerAddress: string | null
  taxNumber: string | null
  vatId: string | null
  contact: string | null
  taxNoteMode: TaxNoteMode
  taxNote: string | null
  numberPrefix: string
  numberIncludeYear: boolean
  numberDigits: number
  footerText: string | null
  showLogo: boolean
}
type TaxNoteMode = 'none' | 'smallBusiness' | 'nonProfit' | 'custom'

const DEFAULTS: InvoiceSettings = {
  invoicesEnabled: false, receiptsEnabled: false, participantDownload: false,
  issuerName: null, issuerAddress: null, taxNumber: null, vatId: null, contact: null,
  taxNoteMode: 'none', taxNote: null,
  numberPrefix: 'RE-', numberIncludeYear: true, numberDigits: 4,
  footerText: null, showLogo: true,
}

// Vorlagen für den Steuerhinweis — der Beleg ist deutsch, daher auch die Vorlagen. Nach der Auswahl frei änderbar.
const TAX_NOTE_MODES: TaxNoteMode[] = ['none', 'smallBusiness', 'nonProfit', 'custom']

export default function InvoiceSettingsSection() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [form, setForm] = useState<InvoiceSettings>(DEFAULTS)
  const [saved, setSaved] = useState(false)

  const { data: loaded } = useQuery<InvoiceSettings>({
    queryKey: ['invoice-settings'],
    queryFn: () => apiClient.get<InvoiceSettings>('/settings/invoice').then(r => r.data),
  })
  useEffect(() => { if (loaded) setForm({ ...DEFAULTS, ...loaded }) }, [loaded])

  const saveMut = useMutation({
    mutationFn: () => apiClient.put('/settings/invoice', form),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['invoice-settings'] })
      qc.invalidateQueries({ queryKey: ['invoice-flags'] })
      setSaved(true)
      setTimeout(() => setSaved(false), 3000)
    },
  })

  const set = <K extends keyof InvoiceSettings>(key: K, value: InvoiceSettings[K]) => setForm(f => ({ ...f, [key]: value }))
  const text = (key: 'issuerName' | 'issuerAddress' | 'taxNumber' | 'vatId' | 'contact' | 'taxNote' | 'footerText') =>
    ({ value: form[key] ?? '', onChange: (e: { target: { value: string } }) => set(key, e.target.value || null) })

  function chooseTaxNote(mode: TaxNoteMode) {
    setForm(f => ({
      ...f,
      taxNoteMode: mode,
      taxNote: mode === 'none' ? null : mode === 'custom' ? f.taxNote : t(`admin.invoiceSettings.taxNoteTemplates.${mode}`),
    }))
  }

  const digits = Math.min(8, Math.max(1, form.numberDigits || 4))
  const example = `${form.numberPrefix}${form.numberIncludeYear ? `${new Date().getFullYear()}-` : ''}${'1'.padStart(digits, '0')}`
  const label = 'text-[0.78rem] text-muted mb-1'
  const check = (key: 'invoicesEnabled' | 'receiptsEnabled' | 'participantDownload' | 'numberIncludeYear' | 'showLogo') => (
    <label className="flex items-center gap-2 text-sm text-content cursor-pointer max-md:min-h-9">
      <input type="checkbox" checked={form[key]} onChange={e => set(key, e.target.checked)} className="w-4 h-4 cursor-pointer accent-red" />
      {t(`admin.invoiceSettings.${key}`)}
    </label>
  )

  return (
    <section className="bg-surface rounded-lg p-6 max-md:p-4 border border-border mb-6">
      <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.invoiceSettings.title')}</h2>
      <p className="text-[0.85rem] text-muted mb-5">{t('admin.invoiceSettings.desc')}</p>

      <div className="flex flex-col gap-1 mb-5">
        {check('invoicesEnabled')}
        {check('receiptsEnabled')}
        {check('participantDownload')}
      </div>

      <div className="grid gap-6 grid-cols-1 md:grid-cols-2">
        <div className="flex flex-col gap-3 min-w-0">
          <p className="text-[0.78rem] text-muted uppercase tracking-wide">{t('admin.invoiceSettings.issuerTitle')}</p>
          <div>
            <p className={label}>{t('admin.invoiceSettings.issuerName')}</p>
            <input {...text('issuerName')} className={`${inpCls} w-full`} placeholder={t('admin.invoiceSettings.issuerNamePlaceholder')} />
          </div>
          <div>
            <p className={label}>{t('admin.invoiceSettings.issuerAddress')}</p>
            <textarea {...text('issuerAddress')} rows={3} className={`${inpCls} w-full resize-y`} placeholder={t('admin.invoiceSettings.issuerAddressPlaceholder')} />
          </div>
          <div className="grid gap-3 grid-cols-1 sm:grid-cols-2">
            <div>
              <p className={label}>{t('admin.invoiceSettings.taxNumber')}</p>
              <input {...text('taxNumber')} className={`${inpCls} w-full`} />
            </div>
            <div>
              <p className={label}>{t('admin.invoiceSettings.vatId')}</p>
              <input {...text('vatId')} className={`${inpCls} w-full`} />
            </div>
          </div>
          <div>
            <p className={label}>{t('admin.invoiceSettings.contact')}</p>
            <textarea {...text('contact')} rows={2} className={`${inpCls} w-full resize-y`} placeholder={t('admin.invoiceSettings.contactPlaceholder')} />
          </div>
          {check('showLogo')}
        </div>

        <div className="flex flex-col gap-3 min-w-0">
          <p className="text-[0.78rem] text-muted uppercase tracking-wide">{t('admin.invoiceSettings.taxNoteTitle')}</p>
          <div>
            <select value={form.taxNoteMode} onChange={e => chooseTaxNote(e.target.value as TaxNoteMode)} className={`${inpCls} w-full`}>
              {TAX_NOTE_MODES.map(m => <option key={m} value={m}>{t(`admin.invoiceSettings.taxNoteModes.${m}`)}</option>)}
            </select>
          </div>
          {form.taxNoteMode !== 'none' && (
            <div>
              <Translatable source={form.taxNote} multiline inputClassName={`${inpCls} w-full resize-y`}>
                <textarea {...text('taxNote')} rows={2} className={`${inpCls} w-full resize-y`} />
              </Translatable>
            </div>
          )}
          <p className="text-[0.75rem] text-muted">{t('admin.invoiceSettings.taxNoteHint')}</p>

          <p className="text-[0.78rem] text-muted uppercase tracking-wide mt-2">{t('admin.invoiceSettings.numberTitle')}</p>
          <div className="flex flex-wrap items-end gap-3">
            <div>
              <p className={label}>{t('admin.invoiceSettings.numberPrefix')}</p>
              <input value={form.numberPrefix} maxLength={20} onChange={e => set('numberPrefix', e.target.value)} className={`${inpCls} w-[120px]`} />
            </div>
            <div>
              <p className={label}>{t('admin.invoiceSettings.numberDigits')}</p>
              <input type="number" min={1} max={8} value={form.numberDigits}
                onChange={e => set('numberDigits', +e.target.value)} className={`${inpCls} w-[80px]`} />
            </div>
            {check('numberIncludeYear')}
          </div>
          <p className="text-[0.75rem] text-muted">{t('admin.invoiceSettings.numberExample', { example })}</p>

          <div className="mt-2">
            <p className={label}>{t('admin.invoiceSettings.footerText')}</p>
            <Translatable source={form.footerText} multiline inputClassName={`${inpCls} w-full resize-y`}>
              <textarea {...text('footerText')} rows={3} className={`${inpCls} w-full resize-y`} placeholder={t('admin.invoiceSettings.footerPlaceholder')} />
            </Translatable>
          </div>
        </div>
      </div>

      {(form.invoicesEnabled || form.receiptsEnabled) && !form.issuerName?.trim() && (
        <p className="mt-4 text-[0.82rem] text-[color:var(--acf-e0a060,#e0a060)]">{t('admin.invoiceSettings.issuerMissing')}</p>
      )}

      <div className="flex gap-3 items-center mt-5">
        <button onClick={() => saveMut.mutate()} className={btnCls} disabled={saveMut.isPending}>
          {saveMut.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
        </button>
        {saved && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
      </div>
    </section>
  )
}
