import { Document, Image, Page, Text, View, StyleSheet } from '@react-pdf/renderer'
import type { TFunction } from 'i18next'
import { pdfStyles } from './pdfStyles'
import type { InvoiceData } from './types'
import { eventDate } from '../../../utils/eventDate'

// Rechnung bzw. Quittung zu einer Anmeldung — in der Sprache der Oberfläche. @react-pdf zeichnet außerhalb des
// React-Baums, darum kommen Übersetzung (t) und Sprachcode für Datum und Beträge (locale) als Eigenschaften herein.
// Umsatzsteuer wird nicht ausgewiesen, nur der Steuerhinweis aus den Einstellungen.

// Geschütztes Leerzeichen der Formatierung durch ein normales ersetzen — sonst verschluckt @react-pdf das folgende Leerzeichen
const eurOf = (locale: string) => {
  const money = new Intl.NumberFormat(locale, { style: 'currency', currency: 'EUR' })
  return (v: number) => money.format(v).replace(/ /g, ' ')
}
const DAY: Intl.DateTimeFormatOptions = { day: '2-digit', month: '2-digit', year: 'numeric' }

const s = StyleSheet.create({
  top: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: 28 },
  logo: { maxHeight: 60, maxWidth: 160, objectFit: 'contain' },
  issuer: { width: '55%', textAlign: 'right', fontSize: 9, color: '#444', lineHeight: 1.35 },
  issuerName: { fontSize: 11, fontFamily: 'Helvetica-Bold', color: '#111', marginBottom: 2 },
  address: { flexDirection: 'row', justifyContent: 'space-between', marginBottom: 24 },
  senderLine: { fontSize: 7, color: '#888', borderBottomWidth: 0.5, borderBottomColor: '#bbb', paddingBottom: 2, marginBottom: 6 },
  recipient: { width: '55%', fontSize: 10.5, lineHeight: 1.35 },
  meta: { width: '40%', fontSize: 9 },
  metaRow: { flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 1.5 },
  metaLabel: { color: '#666' },
  title: { fontSize: 18, fontFamily: 'Helvetica-Bold', marginBottom: 6 },
  intro: { fontSize: 10, color: '#333', marginBottom: 14, lineHeight: 1.4 },
  row: { flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: '#eee', paddingVertical: 5 },
  pos: { width: '8%', fontSize: 9, color: '#888' },
  name: { width: '67%', fontSize: 10 },
  amount: { width: '25%', fontSize: 10, textAlign: 'right' },
  receiptName: { width: '75%', fontSize: 10 },
  sumRow: { flexDirection: 'row', justifyContent: 'flex-end', paddingVertical: 3 },
  sumLabel: { width: '45%', fontSize: 10, color: '#444' },
  sumValue: { width: '25%', fontSize: 10, textAlign: 'right' },
  strong: { fontFamily: 'Helvetica-Bold', color: '#111' },
  box: { marginTop: 18, padding: 10, backgroundColor: '#f5f5f5', fontSize: 9.5, lineHeight: 1.4 },
  note: { marginTop: 14, fontSize: 9, color: '#444', lineHeight: 1.4 },
  footer: { position: 'absolute', bottom: '1cm', left: '1.5cm', right: '1.5cm', borderTopWidth: 1, borderTopColor: '#ddd', paddingTop: 5, fontSize: 7.5, color: '#888', textAlign: 'center', lineHeight: 1.35 },
})

const STATUS_NOTE: Record<string, string> = {
  Cancelled: 'admin.invoicePdf.statusCancelled',
  Transferred: 'admin.invoicePdf.statusTransferred',
}

function MetaRow({ label, value }: { label: string; value: string }) {
  return (
    <View style={s.metaRow}>
      <Text style={s.metaLabel}>{label}</Text>
      <Text>{value}</Text>
    </View>
  )
}

function SumRow({ label, value, strong }: { label: string; value: string; strong?: boolean }) {
  return (
    <View style={s.sumRow}>
      <Text style={strong ? [s.sumLabel, s.strong] : s.sumLabel}>{label}</Text>
      <Text style={strong ? [s.sumValue, s.strong] : s.sumValue}>{value}</Text>
    </View>
  )
}

export function InvoiceDocument({ data, logo, t, locale }: { data: InvoiceData; logo: string | null; t: TFunction; locale: string }) {
  const eur = eurOf(locale)
  const day = (iso: string) => new Date(iso).toLocaleDateString(locale, DAY)
  // Veranstaltungszeitraum: Ortszeit, siehe eventDate
  const eventDay = (iso: string) => eventDate(iso).toLocaleDateString(locale, DAY)
  const receipt = data.kind === 'receipt'
  const { issuer, recipient, event } = data
  const period = eventDay(event.startDate) === eventDay(event.endDate) ? eventDay(event.startDate) : `${eventDay(event.startDate)} – ${eventDay(event.endDate)}`
  const senderLine = [issuer.name, issuer.address?.replace(/\s*\n\s*/g, ', ')].filter(Boolean).join(' · ')
  const taxIds = [issuer.taxNumber && t('admin.invoicePdf.taxNumber', { value: issuer.taxNumber }), issuer.vatId && t('admin.invoicePdf.vatId', { value: issuer.vatId })].filter(Boolean) as string[]
  const pay = data.payment

  return (
    <Document title={receipt ? t('admin.invoicePdf.docTitleReceipt', { event: event.title }) : t('admin.invoicePdf.docTitleInvoice', { number: data.invoiceNumber ?? '' })} author={issuer.name ?? undefined}>
      <Page size="A4" style={{ ...pdfStyles.page, fontSize: 10, paddingBottom: '2.6cm' }}>
        <View style={s.top}>
          <View>{logo ? <Image src={logo} style={s.logo} /> : null}</View>
          <View style={s.issuer}>
            {issuer.name && <Text style={s.issuerName}>{issuer.name}</Text>}
            {issuer.address && <Text>{issuer.address}</Text>}
            {issuer.contact && <Text style={{ marginTop: 3 }}>{issuer.contact}</Text>}
            {taxIds.map(line => <Text key={line}>{line}</Text>)}
          </View>
        </View>

        <View style={s.address}>
          <View style={s.recipient}>
            {senderLine && <Text style={s.senderLine}>{senderLine}</Text>}
            <Text style={s.strong}>{recipient.name}</Text>
            {recipient.address
              ? <Text>{recipient.address.replace(/,\s*/g, '\n')}</Text>
              : <Text style={{ color: '#666' }}>{recipient.email}</Text>}
          </View>
          <View style={s.meta}>
            {data.invoiceNumber && <MetaRow label={t('admin.invoicePdf.invoiceNumber')} value={data.invoiceNumber} />}
            <MetaRow label={receipt ? t('admin.invoicePdf.date') : t('admin.invoicePdf.invoiceDate')} value={day(data.date)} />
            <MetaRow label={t('admin.invoicePdf.servicePeriod')} value={period} />
            {data.ticketNumber != null && <MetaRow label={t('admin.invoicePdf.ticket')} value={`#${data.ticketNumber}`} />}
            {data.category && <MetaRow label={t('admin.invoicePdf.category')} value={data.category} />}
          </View>
        </View>

        <Text style={s.title}>{receipt ? t('admin.invoicePdf.receipt') : t('admin.invoicePdf.invoice')}</Text>

        {receipt && pay ? (
          <>
            <Text style={s.intro}>
              {data.invoiceNumber
                ? t('admin.invoicePdf.receiptIntroWithInvoice', { name: recipient.name, event: event.title, number: data.invoiceNumber })
                : t('admin.invoicePdf.receiptIntro', { name: recipient.name, event: event.title })}
            </Text>
            <View style={s.row}>
              <Text style={s.receiptName}>{t('admin.invoicePdf.ticketAndAddons')}</Text>
              <Text style={s.amount}>{eur(pay.towardsPrice)}</Text>
            </View>
            {pay.surcharge > 0 && (
              <View style={s.row}>
                <Text style={s.receiptName}>{t('admin.invoicePdf.cashSurcharge')}</Text>
                <Text style={s.amount}>{eur(pay.surcharge)}</Text>
              </View>
            )}
            {pay.deposit > 0 && (
              <View style={s.row}>
                <Text style={s.receiptName}>{t('admin.invoicePdf.deposit')}</Text>
                <Text style={s.amount}>{eur(pay.deposit)}</Text>
              </View>
            )}
            <View style={{ marginTop: 6 }}>
              <SumRow label={t('admin.invoicePdf.received')} value={eur(pay.received)} strong />
              <SumRow label={t('admin.invoicePdf.bookingTotal')} value={eur(data.total)} />
              <SumRow label={data.outstanding > 0 ? t('admin.invoicePdf.stillOpenPartial') : t('admin.invoicePdf.stillOpen')} value={eur(data.outstanding)} />
            </View>
            {pay.method && <Text style={s.note}>{t('admin.invoicePdf.paymentMethod', { method: pay.method })}</Text>}
            <Text style={s.note}>{t('admin.invoicePdf.machineGenerated')}</Text>
          </>
        ) : (
          <>
            <Text style={s.intro}>{t('admin.invoicePdf.invoiceIntro', { event: event.title, period })}</Text>
            <View style={pdfStyles.tableHead}>
              <Text style={[pdfStyles.th, { width: '8%' }]}>{t('admin.invoicePdf.colPos')}</Text>
              <Text style={[pdfStyles.th, { width: '67%' }]}>{t('admin.invoicePdf.colName')}</Text>
              <Text style={[pdfStyles.th, { width: '25%', textAlign: 'right' }]}>{t('admin.invoicePdf.colAmount')}</Text>
            </View>
            {data.lines.map((l, i) => (
              <View key={i} style={s.row} wrap={false}>
                <Text style={s.pos}>{i + 1}</Text>
                <Text style={s.name}>{l.name}</Text>
                <Text style={s.amount}>{eur(l.amount)}</Text>
              </View>
            ))}
            <View style={{ marginTop: 6 }} wrap={false}>
              <SumRow label={t('admin.invoicePdf.invoiceTotal')} value={eur(data.total)} strong />
              {data.paid > 0 && <SumRow label={t('admin.invoicePdf.alreadyPaid')} value={eur(-data.paid)} />}
              <SumRow label={data.outstanding > 0 ? t('admin.invoicePdf.amountDue') : t('admin.invoicePdf.paidInFull')} value={eur(data.outstanding)} strong={data.outstanding > 0} />
            </View>
            {data.bank && data.outstanding > 0 && (
              <View style={s.box} wrap={false}>
                <Text>
                  {data.dueDate
                    ? t('admin.invoicePdf.pleaseTransferUntil', { amount: eur(data.outstanding), date: day(data.dueDate) })
                    : t('admin.invoicePdf.pleaseTransfer', { amount: eur(data.outstanding) })}
                </Text>
                <Text style={{ marginTop: 4 }}>{t('admin.invoicePdf.accountHolder', { value: data.bank.accountHolder })}</Text>
                <Text>{t('admin.invoicePdf.iban', { value: data.bank.iban })}</Text>
                {data.bank.bic && <Text>{t('admin.invoicePdf.bic', { value: data.bank.bic })}</Text>}
                {data.bank.bank && <Text>{t('admin.invoicePdf.bank', { value: data.bank.bank })}</Text>}
                {data.bank.reference && <Text>{t('admin.invoicePdf.reference', { value: data.bank.reference })}</Text>}
              </View>
            )}
          </>
        )}

        {STATUS_NOTE[data.status] && <Text style={[s.note, s.strong]}>{t(STATUS_NOTE[data.status])}</Text>}
        {data.taxNote && <Text style={s.note}>{data.taxNote}</Text>}

        <View style={s.footer} fixed>
          {data.footerText && <Text>{data.footerText}</Text>}
          <Text render={({ pageNumber, totalPages }) => totalPages > 1 ? t('admin.invoicePdf.page', { page: pageNumber, total: totalPages }) : ''} />
        </View>
      </Page>
    </Document>
  )
}
