import { useState, useEffect, useRef } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { useAdminEvents } from '../../hooks/useAdminEvents'
import { inpCls, btnCls } from './settingsShared'
import { Translatable } from '../../components/admin/LocalizedField'
import CancellationPolicyEditor from '../../components/admin/CancellationPolicyEditor'
import { DEFAULT_POLICY, normalizePolicy, type CancellationPolicy } from '../../utils/cancellationPolicy'
import { euro } from '../../utils/money'
import { formatDate } from '../../utils/format'
import { sepaClean, sepaCleanTemplate, sepaInvalidChars } from '../../utils/sepa'

interface PaymentRecipient {
  id: string
  name: string
  kontoinhaber: string
  iban: string
  bic?: string | null
  bank?: string | null
  sortOrder: number
}
interface RecipientsResponse { recipients: PaymentRecipient[]; defaultRecipientId: string | null }
interface PayPalRecipient { id: string; name: string; payPalMeName: string; url: string }


interface EventCategory { id: string; name: string; price?: number }
interface EventAddon { id: string; name: string; price?: number }
interface EventDetail { id: string; participantCategories: EventCategory[]; additionalBookings: EventAddon[] }

interface PaymentRequestTemplate {
  subject: string
  introText: string
  verwendungszweck?: string
  deadlineDays?: number
  footerText?: string
}

// Die Platzhalter ({{vorname}} …) ersetzt erst der Server beim Versand: Sie müssen wörtlich im Text stehen bleiben,
// darum bekommt i18next jeden Platzhalter als seinen eigenen Wert.
const KEEP_VARIABLES = Object.fromEntries(
  ['vorname', 'nachname', 'veranstaltung', 'betrag', 'frist', 'ticketnummer', 'code'].map(v => [v, `{{${v}}}`]))

// Vorgabe, solange noch keine Vorlage gespeichert ist – in der Sprache der Oberfläche
function defaultTemplate(t: TFunction): PaymentRequestTemplate {
  return {
    subject: t('admin.paymentRequestTemplate.defaults.subject', KEEP_VARIABLES),
    introText: t('admin.paymentRequestTemplate.defaults.introText', KEEP_VARIABLES),
    verwendungszweck: t('admin.paymentRequestTemplate.defaults.purpose', KEEP_VARIABLES),
    deadlineDays: 14,
    footerText: t('admin.paymentRequestTemplate.defaults.footerText', KEEP_VARIABLES),
  }
}

const VARIABLES = [
  { key: '{{vorname}}',       labelKey: 'firstName' },
  { key: '{{nachname}}',      labelKey: 'lastName' },
  { key: '{{veranstaltung}}', labelKey: 'eventName' },
  { key: '{{betrag}}',        labelKey: 'amount' },
  { key: '{{frist}}',         labelKey: 'deadline' },
  { key: '{{ticketnummer}}',  labelKey: 'ticketNumber' },
  { key: '{{code}}',          labelKey: 'code' },
] as const

const EMPTY_RECIPIENT_FORM = { name: '', kontoinhaber: '', iban: '', bic: '', bank: '' }

function buildPreviewHtml(t: TFunction, tpl: PaymentRequestTemplate, recipient: PaymentRecipient | undefined, payPal: PayPalRecipient | undefined): string {
  const p = (key: string, options?: Record<string, unknown>) => t(`admin.paymentRequestTemplate.preview.${key}`, options)
  const firstName = t('admin.paymentRequestTemplate.sample.firstName')
  const lastName = t('admin.paymentRequestTemplate.sample.lastName')
  const eventTitle = t('admin.paymentRequestTemplate.sample.event')
  const totalAmount = 75.0
  const cryptCode = 'ABCDEF123456'
  const ticketNumber = '42'

  const deadlineDays = tpl.deadlineDays ?? 14
  const deadlineDate = new Date()
  deadlineDate.setDate(deadlineDate.getDate() + deadlineDays)
  const deadline = formatDate(deadlineDate, { day: '2-digit', month: '2-digit', year: 'numeric' })

  function replace(s: string) {
    return s
      .replace(/{{vorname}}/g, firstName)
      .replace(/{{nachname}}/g, lastName)
      .replace(/{{veranstaltung}}/g, eventTitle)
      .replace(/{{betrag}}/g, euro(totalAmount))
      .replace(/{{frist}}/g, deadline)
      .replace(/{{code}}/g, cryptCode)
      .replace(/{{ticketnummer}}/g, ticketNumber)
  }
  function replaceVwz(s: string) {
    return s
      .replace(/{{vorname}}/g, firstName)
      .replace(/{{nachname}}/g, lastName)
      .replace(/{{veranstaltung}}/g, eventTitle)
      .replace(/{{betrag}}/g, euro(totalAmount))
      .replace(/{{frist}}/g, deadline)
      .replace(/{{code}}/g, ticketNumber)
      .replace(/{{ticketnummer}}/g, ticketNumber)
  }

  const subject = replace(tpl.subject || '')
  const introHtml = replace(tpl.introText || '').replace(/\n/g, '<br>')
  const footerHtml = tpl.footerText ? replace(tpl.footerText).replace(/\n/g, '<br>') : null
  // Wie beim Versand: Verwendungszweck und Kontoinhaber nur im SEPA-Zeichensatz (PaymentRequestData.Purpose, Sepa.Clean)
  const verwendungszweck = tpl.verwendungszweck ? sepaClean(replaceVwz(tpl.verwendungszweck)) || null : null

  const amountRow = `<tr><td style="padding:6px 0;width:150px;"><strong>${p('amount')}</strong></td><td style="font-size:1.1em;font-weight:bold;color:#222;">${euro(totalAmount)}</td></tr>`
  const bankRow = recipient?.bank ? `<tr><td style="padding:6px 0;"><strong>${p('bank')}</strong></td><td>${recipient.bank}</td></tr>` : ''
  const vwzRow = verwendungszweck ? `<tr><td style="padding:6px 0;"><strong>${p('purpose')}</strong></td><td>${verwendungszweck}</td></tr>` : ''
  const deadlineRow = `<tr><td style="padding:6px 0;"><strong>${p('deadline')}</strong></td><td><strong style="color:#8b0000;">${deadline}</strong></td></tr>`
  const footerSection = footerHtml ? `<p style="margin-top:20px;color:#555;">${footerHtml}</p>` : ''
  // Wie im Backend (EmailTemplateService.PayPalBlock): Knopf mit offenem Betrag, Hinweis auf den Verwendungszweck als Nachricht
  const payPalSection = payPal ? `
    <div style="margin-top:16px;padding-top:12px;border-top:1px solid #e3d6b0;">
      <p style="margin:0 0 10px 0;color:#5a3c00;">${p('payPalIntro')}</p>
      <a href="${payPal.url}/${totalAmount.toFixed(2)}EUR" style="display:inline-block;background:#0070ba;color:#fff;padding:10px 20px;border-radius:5px;text-decoration:none;font-weight:bold;">${p('payPalButton', { amount: euro(totalAmount) })}</a>
      <p style="margin:10px 0 0 0;color:#5a3c00;font-size:0.9em;">${p('payPalMessage')} <strong>${verwendungszweck ?? p('ticketFallback', { number: ticketNumber })}</strong></p>
    </div>` : ''

  return `<!DOCTYPE html><html><head><meta charset="utf-8"><title>${subject}</title></head>
<body style="font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:24px;color:#222;background:#fff;">
  <h1 style="color:#8b0000;margin-bottom:4px;">${eventTitle}</h1>
  <h2 style="font-weight:normal;color:#555;margin-top:0;">${p('heading')}</h2>
  <p>${p('greeting', { firstName })}</p>
  <p>${introHtml}</p>
  <div style="background:#f8f4e8;border-left:4px solid #8b6000;padding:20px;margin:24px 0;border-radius:4px;">
    <p style="margin:0 0 12px 0;font-weight:bold;color:#5a3c00;">${p('bankDetails')}</p>
    <table style="font-size:0.95em;color:#333;width:100%;border-collapse:collapse;">
      ${amountRow}
      <tr><td style="padding:6px 0;width:150px;"><strong>${p('accountHolder')}</strong></td><td>${sepaClean(recipient?.kontoinhaber) || '—'}</td></tr>
      <tr><td style="padding:6px 0;"><strong>${p('iban')}</strong></td><td style="white-space:nowrap;">${recipient?.iban || '—'}</td></tr>
      <tr><td style="padding:6px 0;"><strong>${p('bic')}</strong></td><td>${recipient?.bic || '—'}</td></tr>
      ${bankRow}
      ${vwzRow}
      ${deadlineRow}
    </table>
    ${payPalSection}
  </div>
  ${footerSection}
  <hr style="margin:32px 0;border:none;border-top:1px solid #ddd;">
  <p style="font-size:0.8em;color:#999;margin-top:24px;">
    ${p('accessCode')} <code style="letter-spacing:0.1em;">${cryptCode}</code>
  </p>
</body></html>`
}

export default function PaymentDataSection() {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()

  // ─── Zahlungsempfänger ───────────────────────────────────────
  const { data: recipientsData } = useQuery<RecipientsResponse>({
    queryKey: ['payment-recipients'],
    queryFn: () => apiClient.get<RecipientsResponse>('/payment-recipients').then(r => r.data),
  })
  const recipients = recipientsData?.recipients ?? []
  const defaultRecipientId = recipientsData?.defaultRecipientId ?? null

  const [editingId, setEditingId] = useState<string | 'new' | null>(null)
  const [recipientForm, setRecipientForm] = useState(EMPTY_RECIPIENT_FORM)

  function startEdit(r: PaymentRecipient) {
    setEditingId(r.id)
    setRecipientError(null)
    setRecipientForm({ name: r.name, kontoinhaber: r.kontoinhaber, iban: r.iban, bic: r.bic ?? '', bank: r.bank ?? '' })
  }
  function startNew() {
    setEditingId('new')
    setRecipientError(null)
    setRecipientForm(EMPTY_RECIPIENT_FORM)
  }

  const [recipientError, setRecipientError] = useState<string | null>(null)
  const recipientFailed = (err: unknown) => {
    const data = (err as { response?: { data?: { error?: string } | string } })?.response?.data
    setRecipientError((typeof data === 'string' ? data : data?.error) ?? t('admin.paymentRequestTemplate.saveFailed'))
  }
  const createRecipientMutation = useMutation({
    mutationFn: () => apiClient.post('/payment-recipients', recipientForm),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['payment-recipients'] }); setEditingId(null); setRecipientError(null) },
    onError: recipientFailed,
  })
  const updateRecipientMutation = useMutation({
    mutationFn: (id: string) => apiClient.put(`/payment-recipients/${id}`, recipientForm),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['payment-recipients'] }); setEditingId(null); setRecipientError(null) },
    onError: recipientFailed,
  })
  const deleteRecipientMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/payment-recipients/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['payment-recipients'] }),
  })
  const setDefaultMutation = useMutation({
    mutationFn: (id: string | null) => apiClient.put('/payment-recipients/default', { id }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['payment-recipients'] }),
  })

  // ─── PayPal-Empfänger ────────────────────────────────────────
  const { data: payPalRecipients = [] } = useQuery<PayPalRecipient[]>({
    queryKey: ['paypal-recipients'],
    queryFn: () => apiClient.get<PayPalRecipient[]>('/paypal-recipients').then(r => r.data),
  })
  const [payPalEditingId, setPayPalEditingId] = useState<string | 'new' | null>(null)
  const [payPalForm, setPayPalForm] = useState({ name: '', payPalMe: '' })
  const [payPalError, setPayPalError] = useState<string | null>(null)
  const savePayPalMutation = useMutation({
    mutationFn: (id: string) => id === 'new'
      ? apiClient.post('/paypal-recipients', payPalForm)
      : apiClient.put(`/paypal-recipients/${id}`, payPalForm),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['paypal-recipients'] }); setPayPalEditingId(null); setPayPalError(null) },
    onError: (err: unknown) =>
      setPayPalError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.payPalRecipients.saveFailed')),
  })
  const deletePayPalMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/paypal-recipients/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['paypal-recipients'] }),
  })
  function startPayPalEdit(r: PayPalRecipient | null) {
    setPayPalEditingId(r?.id ?? 'new')
    setPayPalForm({ name: r?.name ?? '', payPalMe: r?.payPalMeName ?? '' })
    setPayPalError(null)
  }

  // ─── Storno-Staffel (für alle Veranstaltungen, je Event überschreibbar) ──────
  // null = keine Staffel: Selbst-Storno jederzeit ohne Gebühr, Übertragung nur über die Orga
  const [policy, setPolicy] = useState<CancellationPolicy | null>(null)
  const [policySaved, setPolicySaved] = useState(false)
  const [policyError, setPolicyError] = useState<string | null>(null)
  const { data: loadedPolicy } = useQuery<{ policy: CancellationPolicy | null }>({
    queryKey: ['cancellation-policy'],
    queryFn: () => apiClient.get<{ policy: CancellationPolicy | null }>('/settings/cancellation-policy').then(r => r.data),
  })
  useEffect(() => { if (loadedPolicy) setPolicy(normalizePolicy(loadedPolicy.policy)) }, [loadedPolicy])
  const savePolicyMut = useMutation({
    mutationFn: () => apiClient.put('/settings/cancellation-policy', { policy }),
    onSuccess: () => {
      setPolicyError(null); setPolicySaved(true); setTimeout(() => setPolicySaved(false), 3000)
      qc.invalidateQueries({ queryKey: ['cancellation-policy'] })
    },
    onError: (err: unknown) =>
      setPolicyError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.cancellationPolicy.saveFailed')),
  })

  // ─── Inhalts-Template ────────────────────────────────────────
  const [form, setForm] = useState<PaymentRequestTemplate>(() => defaultTemplate(t))
  const [saved, setSaved] = useState(false)
  const iframeRef = useRef<HTMLIFrameElement>(null)

  const { data: loaded } = useQuery<PaymentRequestTemplate | null>({
    queryKey: ['payment-request-template'],
    queryFn: () => apiClient.get<PaymentRequestTemplate | null>('/settings/payment-request-template').then(r => r.data),
  })
  useEffect(() => { if (loaded) setForm(loaded) }, [loaded])
  // Noch nichts gespeichert und nichts geändert: Die Vorgabe folgt der Sprache der Oberfläche (t wechselt mit ihr)
  const shownDefault = useRef(form)
  useEffect(() => {
    if (loaded) return
    setForm(current => {
      if (current !== shownDefault.current) return current
      shownDefault.current = defaultTemplate(t)
      return shownDefault.current
    })
  }, [t, loaded])

  const previewRecipient = recipients.find(r => r.id === defaultRecipientId)

  useEffect(() => {
    const iframe = iframeRef.current
    if (!iframe) return
    const doc = iframe.contentDocument ?? iframe.contentWindow?.document
    if (!doc) return
    doc.open()
    doc.write(buildPreviewHtml(t, form, previewRecipient, payPalRecipients[0]))
    doc.close()
  }, [form, previewRecipient, payPalRecipients, t])

  const [saveError, setSaveError] = useState<string | null>(null)
  const saveMut = useMutation({
    mutationFn: () => apiClient.put('/settings/payment-request-template', form),
    onSuccess: () => { setSaveError(null); setSaved(true); setTimeout(() => setSaved(false), 3000) },
    onError: (err: unknown) =>
      setSaveError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.paymentRequestTemplate.saveFailed')),
  })
  // Verwendungszweck nur im SEPA-Zeichensatz; was die Platzhalter einsetzen, bereinigt der Versand
  const purposeInvalid = sepaInvalidChars(form.verwendungszweck, true)

  const set = <K extends keyof PaymentRequestTemplate>(key: K, value: PaymentRequestTemplate[K]) =>
    setForm(f => ({ ...f, [key]: value }))

  // ─── Testmail ────────────────────────────────────────────────
  const [testSlug, setTestSlug] = useState('')
  const [testEventId, setTestEventId] = useState('')
  const [testCategoryId, setTestCategoryId] = useState('')
  const [testAddonIds, setTestAddonIds] = useState<string[]>([])
  const [testEmail, setTestEmail] = useState('')
  const [testSent, setTestSent] = useState(false)
  const [testError, setTestError] = useState<string | null>(null)

  const { data: adminEvents = [] } = useAdminEvents()

  const { data: eventDetail } = useQuery<EventDetail | null>({
    queryKey: ['event-detail-for-test', testEventId],
    queryFn: () => testEventId
      ? apiClient.get<EventDetail>(`/admin/events/${testEventId}`).then(r => r.data)
      : Promise.resolve(null),
    enabled: !!testEventId,
  })

  const testMut = useMutation({
    mutationFn: () => apiClient.post(`/events/${testSlug}/test-payment-request`, {
      email: testEmail,
      categoryId: testCategoryId || null,
      additionalBookingIds: testAddonIds.length > 0 ? testAddonIds : null,
    }),
    onSuccess: () => { setTestSent(true); setTestError(null); setTimeout(() => setTestSent(false), 3000) },
    onError: (err: unknown) => {
      const msg = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      setTestError(msg ?? t('admin.paymentRequestTemplate.sendFailed'))
    },
  })

  return (
    <>
      {/* Zahlungsempfänger */}
      <section className="bg-surface rounded-lg p-6 max-md:p-4 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.paymentRecipients.title')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">{t('admin.paymentRecipients.desc')}</p>

        {recipients.length === 0 && editingId !== 'new' && (
          <p className="text-sm text-muted italic mb-4">{t('admin.paymentRecipients.noneYet')}</p>
        )}

        <div className="flex flex-col gap-2 mb-4">
          {recipients.map(r => (
            <div key={r.id} className="p-3 bg-bg rounded border border-border">
              {editingId === r.id ? (
                <RecipientForm form={recipientForm} setForm={setRecipientForm} error={recipientError}
                  onSave={() => updateRecipientMutation.mutate(r.id)}
                  onCancel={() => setEditingId(null)}
                  pending={updateRecipientMutation.isPending} />
              ) : (
                <div className="flex max-md:flex-wrap items-center gap-3">
                  <label className="flex items-center gap-2 cursor-pointer shrink-0" title={t('admin.paymentRecipients.setDefault')}>
                    <input type="radio" checked={r.id === defaultRecipientId}
                      onChange={() => setDefaultMutation.mutate(r.id)}
                      className="w-4 h-4 cursor-pointer accent-red" />
                  </label>
                  <div className="flex-1 min-w-0 max-md:basis-[calc(100%-2rem)]">
                    <div className="text-sm text-content font-semibold flex flex-wrap items-center gap-2">
                      {r.name}
                      {r.id === defaultRecipientId && (
                        <span className="text-[0.7rem] px-2 py-[0.1rem] rounded-full bg-ac-success-bg-strong text-fg-success-bright">
                          {t('admin.paymentRecipients.isDefault')}
                        </span>
                      )}
                    </div>
                    <div className="text-[0.8rem] text-muted break-words">
                      {r.kontoinhaber} · <code>{r.iban}</code>{r.bic && <> · {r.bic}</>}{r.bank && <> · {r.bank}</>}
                    </div>
                  </div>
                  <button onClick={() => startEdit(r)}
                    className="px-3 py-[0.3rem] max-md:py-2 max-md:ml-7 bg-surface2 border border-border rounded text-muted text-xs cursor-pointer shrink-0">
                    {t('admin.paymentRecipients.edit')}
                  </button>
                  <button
                    onClick={async () => { if (await confirm({ message: t('admin.paymentRecipients.deleteConfirm', { name: r.name }), danger: true })) deleteRecipientMutation.mutate(r.id) }}
                    className="px-3 py-[0.3rem] max-md:py-2 bg-transparent border border-ac-danger-deep rounded text-fg-danger-strong text-xs cursor-pointer shrink-0">
                    {t('admin.paymentRecipients.delete')}
                  </button>
                </div>
              )}
            </div>
          ))}
          {editingId === 'new' && (
            <div className="p-3 bg-bg rounded border border-border">
              <RecipientForm form={recipientForm} setForm={setRecipientForm} error={recipientError}
                onSave={() => createRecipientMutation.mutate()}
                onCancel={() => setEditingId(null)}
                pending={createRecipientMutation.isPending} />
            </div>
          )}
        </div>

        {editingId === null && (
          <button onClick={startNew}
            className="px-4 py-[0.4rem] bg-surface2 border border-border rounded text-sm text-content cursor-pointer">
            + {t('admin.paymentRecipients.add')}
          </button>
        )}
      </section>

      {/* PayPal-Empfänger: eigener Bereich neben den Konten, im Event wählbar (Zahlungsarten) */}
      <section className="bg-surface rounded-lg p-6 max-md:p-4 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.payPalRecipients.title')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">{t('admin.payPalRecipients.desc')}</p>

        {payPalRecipients.length === 0 && payPalEditingId !== 'new' && (
          <p className="text-sm text-muted italic mb-4">{t('admin.payPalRecipients.noneYet')}</p>
        )}

        <div className="flex flex-col gap-2 mb-4">
          {payPalRecipients.map(r => (
            <div key={r.id} className="p-3 bg-bg rounded border border-border">
              {payPalEditingId === r.id ? (
                <PayPalForm form={payPalForm} setForm={setPayPalForm} error={payPalError}
                  onSave={() => savePayPalMutation.mutate(r.id)} onCancel={() => setPayPalEditingId(null)}
                  pending={savePayPalMutation.isPending} />
              ) : (
                <div className="flex max-md:flex-wrap items-center gap-3">
                  <div className="flex-1 min-w-0 max-md:basis-full">
                    <div className="text-sm text-content font-semibold">{r.name}</div>
                    <a href={r.url} target="_blank" rel="noopener noreferrer" className="text-[0.8rem] text-muted break-words">{r.url}</a>
                  </div>
                  <button onClick={() => startPayPalEdit(r)}
                    className="px-3 py-[0.3rem] max-md:py-2 bg-surface2 border border-border rounded text-muted text-xs cursor-pointer shrink-0">
                    {t('admin.paymentRecipients.edit')}
                  </button>
                  <button
                    onClick={async () => { if (await confirm({ message: t('admin.payPalRecipients.deleteConfirm', { name: r.name }), danger: true })) deletePayPalMutation.mutate(r.id) }}
                    className="px-3 py-[0.3rem] max-md:py-2 bg-transparent border border-ac-danger-deep rounded text-fg-danger-strong text-xs cursor-pointer shrink-0">
                    {t('admin.paymentRecipients.delete')}
                  </button>
                </div>
              )}
            </div>
          ))}
          {payPalEditingId === 'new' && (
            <div className="p-3 bg-bg rounded border border-border">
              <PayPalForm form={payPalForm} setForm={setPayPalForm} error={payPalError}
                onSave={() => savePayPalMutation.mutate('new')} onCancel={() => setPayPalEditingId(null)}
                pending={savePayPalMutation.isPending} />
            </div>
          )}
        </div>

        {payPalEditingId === null && (
          <button onClick={() => startPayPalEdit(null)}
            className="px-4 py-[0.4rem] bg-surface2 border border-border rounded text-sm text-content cursor-pointer">
            + {t('admin.payPalRecipients.add')}
          </button>
        )}
      </section>

      {/* Storno-Staffel */}
      <section className="bg-surface rounded-lg p-6 max-md:p-4 border border-border mb-6" data-cancellation-section>
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.cancellationPolicy.title')}</h2>
        <p className="text-[0.85rem] text-muted mb-4">{t('admin.cancellationPolicy.desc')}</p>
        <label className="flex items-start gap-2 text-sm text-content cursor-pointer mb-4">
          <input type="checkbox" className="mt-[3px]" checked={policy != null}
            onChange={e => setPolicy(e.target.checked ? DEFAULT_POLICY : null)} />
          <span>
            {t('admin.cancellationPolicy.enable')}
            {policy == null && <span className="block text-[0.78rem] text-muted">{t('admin.cancellationPolicy.disabledHint')}</span>}
          </span>
        </label>
        {policy && <CancellationPolicyEditor value={policy} onChange={setPolicy} />}
        <div className="flex flex-wrap gap-3 items-center mt-4">
          <button onClick={() => savePolicyMut.mutate()} className={btnCls} disabled={savePolicyMut.isPending}>
            {savePolicyMut.isPending ? t('admin.paymentRequestTemplate.saving') : t('admin.paymentRequestTemplate.save')}
          </button>
          {policySaved && <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">✓ {t('admin.paymentRequestTemplate.saved')}</span>}
          {policyError && <span className="text-fg-danger text-[0.82rem]">{policyError}</span>}
        </div>
      </section>

      {/* Testmail */}
      <section className="bg-surface rounded-lg p-6 max-md:p-4 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.paymentRequestTemplate.testMailTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">{t('admin.paymentRequestTemplate.testMailHint')}</p>
        <div className="grid gap-3 grid-cols-1 md:grid-cols-[1fr_1fr_1fr_200px_auto]">
          <div>
            <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.event')}</p>
            <select
              value={testSlug}
              onChange={e => {
                const slug = e.target.value
                const ev = adminEvents.find(x => x.slug === slug)
                setTestSlug(slug)
                setTestEventId(ev?.id ?? '')
                setTestCategoryId('')
                setTestAddonIds([])
              }}
              className={`${inpCls} max-md:w-full`}>
              <option value="">{t('admin.paymentRequestTemplate.choosePlaceholder')}</option>
              {adminEvents.map(ev => <option key={ev.slug} value={ev.slug}>{ev.title}</option>)}
            </select>
          </div>
          <div>
            <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.categoryOptional')}</p>
            <select value={testCategoryId} onChange={e => setTestCategoryId(e.target.value)} className={`${inpCls} max-md:w-full`} disabled={!testSlug}>
              <option value="">{t('admin.paymentRequestTemplate.noneOption')}</option>
              {(eventDetail?.participantCategories ?? []).filter(c => c.price).map(c => (
                <option key={c.id} value={c.id}>{c.name} ({c.price != null ? euro(c.price) : '—'})</option>
              ))}
            </select>
          </div>
          <div>
            <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.addonsOptional')}</p>
            <div className="flex flex-col gap-1">
              {(eventDetail?.additionalBookings ?? []).filter(b => b.price).map(b => (
                <label key={b.id} className="flex items-center gap-1.5 text-[0.8rem] text-content cursor-pointer">
                  <input type="checkbox" checked={testAddonIds.includes(b.id)}
                    onChange={e => setTestAddonIds(prev => e.target.checked ? [...prev, b.id] : prev.filter(x => x !== b.id))} />
                  {b.name} ({b.price != null ? euro(b.price) : '—'})
                </label>
              ))}
              {!testSlug && <span className="text-[0.78rem] text-muted">{t('admin.paymentRequestTemplate.chooseEventFirst')}</span>}
            </div>
          </div>
          <div>
            <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.targetEmail')}</p>
            <input type="email" value={testEmail} onChange={e => setTestEmail(e.target.value)} placeholder={t('admin.paymentRequestTemplate.testEmailPlaceholder')} className={`${inpCls} max-md:w-full`} />
          </div>
          <div className="flex items-end">
            <button
              onClick={() => testMut.mutate()}
              disabled={!testSlug || !testEmail || testMut.isPending}
              className={`${btnCls} disabled:opacity-50`}>
              {testMut.isPending ? t('admin.paymentRequestTemplate.sending') : t('admin.paymentRequestTemplate.send')}
            </button>
          </div>
        </div>
        {testSent && <p className="mt-2 text-fg-success text-[0.82rem]">✓ {t('admin.paymentRequestTemplate.testQueued')}</p>}
        {testError && <p className="mt-2 text-fg-danger text-[0.82rem]">{testError}</p>}
      </section>

      {/* Inhalt + Vorschau */}
      <section className="bg-surface rounded-lg p-6 max-md:p-4 border border-border">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.paymentRequestTemplate.title')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">{t('admin.paymentRequestTemplate.subtitle')}</p>

        <div className="grid gap-6 grid-cols-1 md:grid-cols-[420px_1fr]">
          <div className="flex flex-col gap-4 min-w-0">
            <div>
              <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.subject')}</p>
              <Translatable source={form.subject} inputClassName={`${inpCls} block w-full box-border`}>
                <input value={form.subject} onChange={e => set('subject', e.target.value)} className={`${inpCls} block w-full box-border`} />
              </Translatable>
            </div>
            <div>
              <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.introText')}</p>
              <Translatable source={form.introText} multiline inputClassName={`${inpCls} block w-full box-border resize-y`}>
                <textarea value={form.introText} onChange={e => set('introText', e.target.value)} rows={4} className={`${inpCls} block w-full box-border resize-y`} />
              </Translatable>
            </div>
            <div>
              <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.footerText')}</p>
              <Translatable source={form.footerText} multiline inputClassName={`${inpCls} block w-full box-border resize-y`}>
                <textarea value={form.footerText ?? ''} onChange={e => set('footerText', e.target.value || undefined)} rows={3} className={`${inpCls} block w-full box-border resize-y`} />
              </Translatable>
            </div>
            <div>
              <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.purpose')}</p>
              <Translatable source={form.verwendungszweck} inputClassName={`${inpCls} block w-full box-border`}>
                <input value={form.verwendungszweck ?? ''} onChange={e => set('verwendungszweck', e.target.value || undefined)}
                  aria-invalid={purposeInvalid.length > 0}
                  className={`${inpCls} block w-full box-border`} placeholder={t('admin.paymentRequestTemplate.defaults.purpose', KEEP_VARIABLES)} />
              </Translatable>
              <SepaHint invalid={purposeInvalid} onReplace={() => set('verwendungszweck', sepaCleanTemplate(form.verwendungszweck ?? '') || undefined)} />
            </div>
            <div>
              <p className="text-[0.78rem] text-muted mb-1">{t('admin.paymentRequestTemplate.deadlineDays')}</p>
              <input type="number" min={1} max={365} value={form.deadlineDays ?? ''}
                onChange={e => set('deadlineDays', e.target.value ? +e.target.value : undefined)}
                className={`${inpCls} w-[100px]`} />
            </div>

            <div className="pt-3 border-t border-border">
              <p className="text-[0.78rem] text-muted uppercase tracking-wide mb-2">{t('admin.paymentRequestTemplate.availableVariables')}</p>
              <div className="flex flex-col gap-1">
                {VARIABLES.map(v => (
                  <div key={v.key} className="flex flex-wrap items-baseline gap-x-2">
                    <code className="text-[0.78rem] text-fg-info shrink-0">{v.key}</code>
                    <span className="text-[0.75rem] text-muted">{t(`admin.paymentRequestTemplate.variables.${v.labelKey}`)}</span>
                  </div>
                ))}
              </div>
            </div>

            <div className="flex gap-3 items-center">
              <button onClick={() => saveMut.mutate()} className={btnCls} disabled={saveMut.isPending || purposeInvalid.length > 0}>
                {saveMut.isPending ? t('admin.paymentRequestTemplate.saving') : t('admin.paymentRequestTemplate.save')}
              </button>
              {saved && <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">✓ {t('admin.paymentRequestTemplate.saved')}</span>}
            </div>
            {saveError && <p className="text-[0.8rem] text-fg-danger m-0">{saveError}</p>}
          </div>

          <div className="flex flex-col min-w-0">
            <span className="text-[0.78rem] text-muted uppercase tracking-wide font-semibold mb-2">{t('admin.paymentRequestTemplate.previewTitle')}</span>
            <div className="border border-border rounded-lg overflow-hidden flex-1 bg-white min-h-[600px]">
              <iframe
                ref={iframeRef}
                title={t('admin.paymentRequestTemplate.previewFrameTitle')}
                sandbox="allow-same-origin"
                className="w-full h-full min-h-[600px] border-none block"
              />
            </div>
          </div>
        </div>
      </section>
    </>
  )
}

// Nicht erlaubte Zeichen (SEPA) unter einem Feld, mit Knopf zum Ersetzen
function SepaHint({ invalid, onReplace }: { invalid: string[]; onReplace: () => void }) {
  const { t } = useTranslation()
  if (invalid.length === 0) return null
  return (
    <div className="mt-1 flex flex-wrap items-center gap-2 text-[0.78rem] text-fg-danger">
      <span>{t('admin.paymentRequestTemplate.sepa.invalid', { chars: invalid.join(' ') })}</span>
      <button type="button" onClick={onReplace}
        className="px-2 py-[0.15rem] bg-surface2 border border-border rounded text-fg text-[0.75rem] cursor-pointer">
        {t('admin.paymentRequestTemplate.sepa.replace')}
      </button>
    </div>
  )
}

function RecipientForm({ form, setForm, error, onSave, onCancel, pending }: {
  form: typeof EMPTY_RECIPIENT_FORM
  setForm: (f: typeof EMPTY_RECIPIENT_FORM) => void
  error: string | null
  onSave: () => void
  onCancel: () => void
  pending: boolean
}) {
  const { t } = useTranslation()
  const holderInvalid = sepaInvalidChars(form.kontoinhaber)
  return (
    <div className="flex flex-col gap-2">
      <div className="grid grid-cols-1 md:grid-cols-2 gap-2">
        <input value={form.name} onChange={e => setForm({ ...form, name: e.target.value })}
          placeholder={t('admin.paymentRecipients.name')} className={`${inpCls} max-md:w-full`} autoFocus />
        <div>
          <input value={form.kontoinhaber} onChange={e => setForm({ ...form, kontoinhaber: e.target.value })}
            aria-invalid={holderInvalid.length > 0}
            placeholder={t('admin.paymentRequestTemplate.accountHolder')} className={`${inpCls} w-full box-border`} />
          <SepaHint invalid={holderInvalid} onReplace={() => setForm({ ...form, kontoinhaber: sepaClean(form.kontoinhaber) })} />
        </div>
      </div>
      <input value={form.iban} onChange={e => setForm({ ...form, iban: e.target.value.toUpperCase() })}
        placeholder="DE00 0000 0000 0000 0000 00" className={`${inpCls} max-md:w-full`} />
      <div className="grid grid-cols-1 md:grid-cols-2 gap-2">
        <input value={form.bic} onChange={e => setForm({ ...form, bic: e.target.value.toUpperCase() })}
          placeholder={t('admin.paymentRequestTemplate.bic')} className={`${inpCls} max-md:w-full`} />
        <input value={form.bank} onChange={e => setForm({ ...form, bank: e.target.value })}
          placeholder={t('admin.paymentRequestTemplate.bank')} className={`${inpCls} max-md:w-full`} />
      </div>
      {error && <p className="text-[0.8rem] text-fg-danger m-0">{error}</p>}
      <div className="flex gap-2 [&>button]:max-md:py-2">
        <button onClick={onSave} disabled={pending || !form.name.trim() || holderInvalid.length > 0}
          className="px-3 py-[0.3rem] bg-[#4466ff] border-0 rounded text-white text-xs cursor-pointer disabled:opacity-50">
          {t('admin.settings.save')}
        </button>
        <button onClick={onCancel} className="px-3 py-[0.3rem] bg-surface2 border border-border rounded text-muted text-xs cursor-pointer">
          {t('admin.settings.cancel')}
        </button>
      </div>
    </div>
  )
}

function PayPalForm({ form, setForm, error, onSave, onCancel, pending }: {
  form: { name: string; payPalMe: string }
  setForm: (f: { name: string; payPalMe: string }) => void
  error: string | null
  onSave: () => void
  onCancel: () => void
  pending: boolean
}) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-col gap-2">
      <div className="grid grid-cols-1 md:grid-cols-2 gap-2">
        <input value={form.name} onChange={e => setForm({ ...form, name: e.target.value })}
          placeholder={t('admin.payPalRecipients.name')} className={`${inpCls} max-md:w-full`} autoFocus />
        <input value={form.payPalMe} onChange={e => setForm({ ...form, payPalMe: e.target.value })}
          placeholder={t('admin.payPalRecipients.payPalMePlaceholder')} className={`${inpCls} max-md:w-full`} />
      </div>
      <p className="text-[0.75rem] text-muted m-0">{t('admin.payPalRecipients.payPalMeHint')}</p>
      {error && <p className="text-[0.8rem] text-fg-danger m-0">{error}</p>}
      <div className="flex gap-2 [&>button]:max-md:py-2">
        <button onClick={onSave} disabled={pending || !form.name.trim() || !form.payPalMe.trim()}
          className="px-3 py-[0.3rem] bg-[#4466ff] border-0 rounded text-white text-xs cursor-pointer disabled:opacity-50">
          {t('admin.settings.save')}
        </button>
        <button onClick={onCancel} className="px-3 py-[0.3rem] bg-surface2 border border-border rounded text-muted text-xs cursor-pointer">
          {t('admin.settings.cancel')}
        </button>
      </div>
    </div>
  )
}
