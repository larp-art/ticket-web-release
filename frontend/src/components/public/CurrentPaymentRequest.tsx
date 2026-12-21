import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { euro } from '../../utils/money'
import { eventDate } from '../../utils/eventDate'
import { uiLocale } from '../../utils/format'
import { errorText } from '../../utils/errorText'

interface CurrentPayment {
  total: number
  paid: number
  amountDue: number
  deadline?: string | null
  bankTransfer?: {
    accountHolder: string
    iban: string
    bic?: string | null
    bank?: string | null
    purpose?: string | null
    qrSvg?: string | null
  } | null
  payPalUrl?: string | null
  loadedAt: string
}

// IBAN in Vierergruppen, wie auf Überweisungsträgern
const groupedIban = (iban: string) => iban.replace(/(.{4})(?=.)/g, '$1 ')

// "Aktuelle Zahlungsaufforderung" auf Meine Buchung: offener Betrag zum heutigen Preis mit Kontodaten und QR-Code für die
// Überweisung. Neu laden holt den Stand von jetzt (z.B. nach einem Wechsel der Preisstufe) und frischt die Buchung mit auf.
export default function CurrentPaymentRequest({ email, code, onReloaded, onInactive }: {
  email: string
  code: string
  onReloaded: () => void
  onInactive: (err: unknown) => Promise<boolean>
}) {
  const { t } = useTranslation()
  const [data, setData] = useState<CurrentPayment | null>(null)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [copied, setCopied] = useState<'iban' | 'purpose' | null>(null)

  async function load() {
    setLoading(true)
    setError(null)
    try {
      const res = await apiClient.post<CurrentPayment>('/ticket-portal/my-booking/payment-request/current', { email, code })
      if (data) onReloaded()
      setData(res.data)
    } catch (e: unknown) {
      if (await onInactive(e)) return
      setData(null)
      setError(errorText(e) ?? t('public.myBooking.currentPayment.failed'))
    } finally {
      setLoading(false)
    }
  }

  function copy(kind: 'iban' | 'purpose', text: string) {
    navigator.clipboard.writeText(text).then(() => {
      setCopied(kind)
      setTimeout(() => setCopied(c => (c === kind ? null : c)), 2000)
    }).catch(() => {})
  }

  const bank = data?.bankTransfer
  const row = 'flex flex-wrap gap-x-3 py-1 text-sm'
  const label = 'min-w-[140px] text-muted'
  const copyButton = (kind: 'iban' | 'purpose', text: string) => (
    <button type="button" onClick={() => copy(kind, text)}
      className="bg-transparent border-0 p-0 text-xs text-muted underline cursor-pointer">
      {copied === kind ? t('public.myBooking.currentPayment.copied') : t('public.myBooking.currentPayment.copy')}
    </button>
  )

  return (
    <div data-current-payment>
      <p className="text-sm text-muted mb-2">{t('public.myBooking.currentPayment.hint')}</p>
      <button onClick={load} disabled={loading}
        className="px-4 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-60">
        {loading ? t('public.myBooking.currentPayment.loading')
          : data ? t('public.myBooking.currentPayment.reload') : t('public.myBooking.currentPayment.show')}
      </button>
      {error && <p className="text-sm mt-2 text-[#f66]">{error}</p>}

      {data && (
        <div className="mt-4 p-4 rounded border border-border bg-surface flex flex-wrap gap-6 items-start" data-current-payment-panel>
          <div className="flex-1 min-w-[260px]">
            <div className={row}>
              <span className={label}>{data.paid > 0 ? t('public.myBooking.currentPayment.remaining') : t('public.myBooking.currentPayment.amount')}</span>
              <strong className="text-lg" data-amount-due>{euro(data.amountDue)}</strong>
            </div>
            {data.paid > 0 && (
              <div className={`${row} text-muted`}>
                {t('public.myBooking.currentPayment.totalPaid', { total: euro(data.total), paid: euro(data.paid) })}
              </div>
            )}
            {bank && (
              <>
                <div className={row}><span className={label}>{t('public.myBooking.currentPayment.accountHolder')}</span><span>{bank.accountHolder}</span></div>
                <div className={row}>
                  <span className={label}>{t('public.myBooking.currentPayment.iban')}</span>
                  <span className="whitespace-nowrap">{groupedIban(bank.iban)}</span>
                  {copyButton('iban', bank.iban)}
                </div>
                {bank.bic && <div className={row}><span className={label}>{t('public.myBooking.currentPayment.bic')}</span><span>{bank.bic}</span></div>}
                {bank.bank && <div className={row}><span className={label}>{t('public.myBooking.currentPayment.bank')}</span><span>{bank.bank}</span></div>}
                {bank.purpose && (
                  <div className={row}>
                    <span className={label}>{t('public.myBooking.currentPayment.purpose')}</span>
                    <span className="break-words">{bank.purpose}</span>
                    {copyButton('purpose', bank.purpose)}
                  </div>
                )}
              </>
            )}
            {data.deadline && (
              <div className={row}>
                <span className={label}>{t('public.myBooking.currentPayment.deadline')}</span>
                <span>{eventDate(data.deadline).toLocaleDateString(uiLocale())}</span>
              </div>
            )}
            {data.payPalUrl && (
              <a href={data.payPalUrl} target="_blank" rel="noopener noreferrer"
                className="inline-block mt-3 px-4 py-2 rounded bg-[#0070ba] text-white text-sm font-semibold no-underline">
                {t('public.myBooking.currentPayment.payPal', { amount: euro(data.amountDue) })}
              </a>
            )}
            <p className="text-xs text-muted mt-3 mb-0">
              {t('public.myBooking.currentPayment.asOf', { time: new Date(data.loadedAt).toLocaleString(uiLocale(), { dateStyle: 'short', timeStyle: 'short' }) })}
            </p>
          </div>
          {bank?.qrSvg && (
            <div className="flex flex-col items-center gap-2 max-w-[220px]">
              {/* Weißer Grund auch im dunklen Design: Kameras brauchen den Kontrast */}
              <div className="w-[200px] aspect-square bg-white p-1 rounded [&>svg]:w-full [&>svg]:h-full" role="img"
                aria-label={t('public.myBooking.currentPayment.qrAlt')} dangerouslySetInnerHTML={{ __html: bank.qrSvg }} />
              <p className="text-xs text-muted text-center m-0">{t('public.myBooking.currentPayment.qrHint')}</p>
            </div>
          )}
        </div>
      )}
    </div>
  )
}
