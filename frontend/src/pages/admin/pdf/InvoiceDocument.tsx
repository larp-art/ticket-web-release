import { Document, Image, Page, Text, View, StyleSheet } from '@react-pdf/renderer'
import { pdfStyles } from './pdfStyles'
import type { InvoiceData } from './types'
import { eventDate } from '../../../utils/eventDate'

// Rechnung bzw. Quittung zu einer Anmeldung — der Beleg ist immer deutsch (wie die übrigen Druckvorlagen).
// Umsatzsteuer wird nicht ausgewiesen, nur der Steuerhinweis aus den Einstellungen.

const money = new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR' })
// Geschütztes Leerzeichen der Formatierung durch ein normales ersetzen — sonst verschluckt @react-pdf das folgende Leerzeichen
const eur = (v: number) => money.format(v).replace(/ /g, ' ')
const day = (iso: string) => new Date(iso).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })
// Veranstaltungszeitraum: Ortszeit, siehe eventDate
const eventDay = (iso: string) => eventDate(iso).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })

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
  Cancelled: 'Diese Buchung wurde storniert.',
  Transferred: 'Diese Buchung wurde übertragen.',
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

export function InvoiceDocument({ data, logo }: { data: InvoiceData; logo: string | null }) {
  const receipt = data.kind === 'receipt'
  const { issuer, recipient, event } = data
  const period = eventDay(event.startDate) === eventDay(event.endDate) ? eventDay(event.startDate) : `${eventDay(event.startDate)} – ${eventDay(event.endDate)}`
  const senderLine = [issuer.name, issuer.address?.replace(/\s*\n\s*/g, ', ')].filter(Boolean).join(' · ')
  const taxIds = [issuer.taxNumber && `Steuernummer: ${issuer.taxNumber}`, issuer.vatId && `USt-IdNr.: ${issuer.vatId}`].filter(Boolean) as string[]
  const pay = data.payment

  return (
    <Document title={receipt ? `Quittung – ${event.title}` : `Rechnung ${data.invoiceNumber ?? ''}`} author={issuer.name ?? undefined}>
      <Page size="A4" style={{ ...pdfStyles.page, fontSize: 10, paddingBottom: '2.6cm' }}>
        <View style={s.top}>
          <View>{logo ? <Image src={logo} style={s.logo} /> : null}</View>
          <View style={s.issuer}>
            {issuer.name && <Text style={s.issuerName}>{issuer.name}</Text>}
            {issuer.address && <Text>{issuer.address}</Text>}
            {issuer.contact && <Text style={{ marginTop: 3 }}>{issuer.contact}</Text>}
            {taxIds.map(t => <Text key={t}>{t}</Text>)}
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
            {data.invoiceNumber && <MetaRow label="Rechnungsnummer" value={data.invoiceNumber} />}
            <MetaRow label={receipt ? 'Datum' : 'Rechnungsdatum'} value={day(data.date)} />
            <MetaRow label="Leistungszeitraum" value={period} />
            {data.ticketNumber != null && <MetaRow label="Ticket" value={`#${data.ticketNumber}`} />}
            {data.category && <MetaRow label="Kategorie" value={data.category} />}
          </View>
        </View>

        <Text style={s.title}>{receipt ? 'Quittung' : 'Rechnung'}</Text>

        {receipt && pay ? (
          <>
            <Text style={s.intro}>
              Wir bestätigen, dass wir von {recipient.name} für die Teilnahme an „{event.title}“
              {data.invoiceNumber ? ` (Rechnung ${data.invoiceNumber})` : ''} folgenden Betrag erhalten haben:
            </Text>
            <View style={s.row}>
              <Text style={s.receiptName}>Ticket und Zusatzbuchungen</Text>
              <Text style={s.amount}>{eur(pay.towardsPrice)}</Text>
            </View>
            {pay.surcharge > 0 && (
              <View style={s.row}>
                <Text style={s.receiptName}>Barzahlerzuschlag</Text>
                <Text style={s.amount}>{eur(pay.surcharge)}</Text>
              </View>
            )}
            {pay.deposit > 0 && (
              <View style={s.row}>
                <Text style={s.receiptName}>Kaution (erstattungsfähig)</Text>
                <Text style={s.amount}>{eur(pay.deposit)}</Text>
              </View>
            )}
            <View style={{ marginTop: 6 }}>
              <SumRow label="Erhalten" value={eur(pay.received)} strong />
              <SumRow label="Gesamtbetrag der Buchung" value={eur(data.total)} />
              <SumRow label={data.outstanding > 0 ? 'Noch offen (Teilzahlung)' : 'Noch offen'} value={eur(data.outstanding)} />
            </View>
            {pay.method && <Text style={s.note}>Zahlungsart: {pay.method}</Text>}
            <Text style={s.note}>Dieser Beleg wurde maschinell erstellt und ist ohne Unterschrift gültig.</Text>
          </>
        ) : (
          <>
            <Text style={s.intro}>Für die Teilnahme an „{event.title}“ ({period}) berechnen wir:</Text>
            <View style={pdfStyles.tableHead}>
              <Text style={[pdfStyles.th, { width: '8%' }]}>Pos.</Text>
              <Text style={[pdfStyles.th, { width: '67%' }]}>Bezeichnung</Text>
              <Text style={[pdfStyles.th, { width: '25%', textAlign: 'right' }]}>Betrag</Text>
            </View>
            {data.lines.map((l, i) => (
              <View key={i} style={s.row} wrap={false}>
                <Text style={s.pos}>{i + 1}</Text>
                <Text style={s.name}>{l.name}</Text>
                <Text style={s.amount}>{eur(l.amount)}</Text>
              </View>
            ))}
            <View style={{ marginTop: 6 }} wrap={false}>
              <SumRow label="Rechnungsbetrag" value={eur(data.total)} strong />
              {data.paid > 0 && <SumRow label="Bereits bezahlt" value={eur(-data.paid)} />}
              <SumRow label={data.outstanding > 0 ? 'Offener Betrag' : 'Vollständig bezahlt'} value={eur(data.outstanding)} strong={data.outstanding > 0} />
            </View>
            {data.bank && data.outstanding > 0 && (
              <View style={s.box} wrap={false}>
                <Text>
                  Bitte überweise den offenen Betrag ({eur(data.outstanding)})
                  {data.dueDate ? ` bis zum ${day(data.dueDate)}` : ''} auf folgendes Konto:
                </Text>
                <Text style={{ marginTop: 4 }}>Kontoinhaber: {data.bank.accountHolder}</Text>
                <Text>IBAN: {data.bank.iban}</Text>
                {data.bank.bic && <Text>BIC: {data.bank.bic}</Text>}
                {data.bank.bank && <Text>Bank: {data.bank.bank}</Text>}
                {data.bank.reference && <Text>Verwendungszweck: {data.bank.reference}</Text>}
              </View>
            )}
          </>
        )}

        {STATUS_NOTE[data.status] && <Text style={[s.note, s.strong]}>{STATUS_NOTE[data.status]}</Text>}
        {data.taxNote && <Text style={s.note}>{data.taxNote}</Text>}

        <View style={s.footer} fixed>
          {data.footerText && <Text>{data.footerText}</Text>}
          <Text render={({ pageNumber, totalPages }) => totalPages > 1 ? `Seite ${pageNumber} / ${totalPages}` : ''} />
        </View>
      </Page>
    </Document>
  )
}
