import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { EventRegistration } from '../../../types/registration'
import { uiLocale } from '../../../utils/format'
import { RegistrationMailLog } from '../RegistrationMailLog'
import { useTickets } from './ticketsContext'
import type { RegistrationPrice } from './helpers'
import { blacklistColors } from './constants'
import { Detail } from './ui'
import { DetailActions } from './DetailActions'
import { PaymentSummary } from './PaymentSummary'
import { CharacterSection } from './CharacterSection'
import { InfomailPreview } from './InfomailPreview'

/** Aufgeklappte Anmeldung: Aktionen, OT-Angaben mit Zahlung, Charakter und Bewerbungen, Infosammlung, Mail-Protokoll */
export function RegistrationDetail({ reg, price, dueDate, paidSaving, receivedOn, onReceivedOnChange, charTypeInput, onCharTypeInput }: {
  reg: EventRegistration
  price: RegistrationPrice
  dueDate: Date | null
  paidSaving: boolean
  receivedOn: string | undefined
  onReceivedOnChange: (day: string) => void
  charTypeInput: string | undefined
  onCharTypeInput: (value: string) => void
}) {
  const { t } = useTranslation()
  const { slug, data, infomailTemplates } = useTickets()
  const blacklistHit = data.blacklistHits?.[reg.id]
  const bl = blacklistColors(reg.status)
  const category = data.categories[reg.participantCategoryId]

  return (
    <div className="border-t border-ac-line-soft p-3 md:p-5 bg-ac-sunken">
      {blacklistHit && (
        <div className="mb-4 rounded px-4 py-3 text-[0.85rem]" style={{ background: bl.noticeBg, border: `1px solid ${bl.border}`, color: bl.noticeText }}>
          <div className="font-bold mb-1">{t('admin.eventTickets.blacklistNoticeTitle')}</div>
          <div>{t('admin.eventTickets.blacklistNoticeKind', { kind: t(`admin.blacklist.kind.${blacklistHit.kind}`) })}</div>
          {blacklistHit.reason && <div className="mt-1 whitespace-pre-wrap">{t('admin.eventTickets.blacklistNoticeReason')} {blacklistHit.reason}</div>}
          {blacklistHit.entryId
            ? <Link to="/admin/settings/tickets/blacklist" className="inline-block mt-2 text-[0.8rem]" style={{ color: bl.link }}>{t('admin.eventTickets.blacklistOpen')}</Link>
            : <div className="mt-1 text-[0.78rem]" style={{ color: bl.muted }}>{t('admin.eventTickets.blacklistAskAdmin')}</div>}
        </div>
      )}
      <DetailActions reg={reg} />
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6 text-[0.85rem]">
        {/* Links: OT-Infos */}
        <div className="flex flex-col gap-2">
          <Detail label={t('admin.eventTickets.detailName')} value={`${reg.firstName} ${reg.lastName}`} />
          <Detail label={t('admin.eventTickets.detailEmail')} value={reg.email} />
          <Detail label={t('admin.eventTickets.detailAddress')} value={reg.address} />
          <Detail label={t('admin.eventTickets.detailBirthDate')} value={new Date(reg.birthDate).toLocaleDateString(uiLocale())} />
          <Detail label={t('admin.eventTickets.detailCategory')} value={category ?? '—'} />
          {reg.importantInfo && <Detail label={t('admin.eventTickets.detailImportantInfo')} value={reg.importantInfo} />}
          {reg.importantInfo && reg.healthConsentAt && (
            <Detail label={t('admin.eventTickets.detailHealthConsent')} value={new Date(reg.healthConsentAt).toLocaleString(uiLocale(), { dateStyle: 'medium', timeStyle: 'short' })} />
          )}
          {reg.categoryInfo && <Detail label={category ? t('admin.eventTickets.detailCategoryInfo', { category }) : t('admin.eventTickets.detailExtraInfo')} value={reg.categoryInfo} />}
          {reg.customFieldAnswersJson && (() => {
            try {
              const answers: Record<string, string | string[]> = JSON.parse(reg.customFieldAnswersJson)
              return (data.registrationFields ?? []).map(f => {
                const val = answers[f.id]
                if (!val || (Array.isArray(val) && val.length === 0)) return null
                return <Detail key={f.id} label={f.label} value={Array.isArray(val) ? val.join(', ') : val} />
              })
            } catch { return null }
          })()}
          <Detail label={t('admin.eventTickets.detailAgb')} value={reg.agbAccepted ? t('admin.eventTickets.yes') : t('admin.eventTickets.no')} />
          {reg.ticketNumber != null && <Detail label={t('admin.eventTickets.detailTicketNumber')} value={`#${reg.ticketNumber}`} />}
          {reg.invoiceNumber && <Detail label={t('admin.eventTickets.detailInvoiceNumber')} value={reg.invoiceNumber} />}
          {reg.cryptCode != null && <Detail label={t('admin.eventTickets.detailCode')} value={reg.cryptCode} mono />}
          <PaymentSummary reg={reg} price={price} dueDate={dueDate} paidSaving={paidSaving}
            receivedOn={receivedOn} onReceivedOnChange={onReceivedOnChange} />
        </div>

        {/* Rechts: IT / Charakter & Bewerbung */}
        <CharacterSection reg={reg} charTypeInput={charTypeInput} onCharTypeInput={onCharTypeInput} />
      </div>

      {/* Infosammlung-Vorschau */}
      {infomailTemplates.length > 0 && <InfomailPreview reg={reg} />}

      {/* Mail-Protokoll */}
      <RegistrationMailLog slug={slug} registrationId={reg.id} />
    </div>
  )
}
