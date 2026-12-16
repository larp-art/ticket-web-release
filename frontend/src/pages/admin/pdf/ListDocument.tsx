import { Document, Page, Text, View } from '@react-pdf/renderer'
import type { TFunction } from 'i18next'
import { pdfStyles } from './pdfStyles'
import type { PrintRegistration } from './types'

interface Props {
  eventTitle: string
  listTitle: string
  people: PrintRegistration[]
  categories: Record<string, string>
  /** @react-pdf zeichnet außerhalb des React-Baums: Übersetzung hereinreichen */
  t: TFunction
}

export function ListDocument({ eventTitle, listTitle, people, categories, t }: Props) {
  return (
    <Document>
      <Page size="A4" style={pdfStyles.page}>
        <View style={pdfStyles.header}>
          <Text style={pdfStyles.headerSub}>{eventTitle}</Text>
          <Text style={{ ...pdfStyles.headerTitle, fontSize: 16 }}>{listTitle}</Text>
          <Text style={pdfStyles.headerCount}>{t('admin.druckerei.personCount', { count: people.length })}</Text>
        </View>

        <View style={pdfStyles.tableHead}>
          <Text style={{ ...pdfStyles.th, width: '6%' }}>{t('admin.druckerei.pdf.colNumber')}</Text>
          <Text style={{ ...pdfStyles.th, width: '22%' }}>{t('admin.druckerei.pdf.colName')}</Text>
          <Text style={{ ...pdfStyles.th, width: '17%' }}>{t('admin.druckerei.pdf.colGroup')}</Text>
          <Text style={{ ...pdfStyles.th, width: '17%' }}>{t('admin.druckerei.pdf.colRoom')}</Text>
          <Text style={{ ...pdfStyles.th, width: '18%' }}>{t('admin.druckerei.pdf.colCategory')}</Text>
          <Text style={{ ...pdfStyles.th, width: '14%' }}>{t('admin.druckerei.pdf.colCharacterType')}</Text>
          <Text style={{ ...pdfStyles.th, width: '6%' }}>{t('admin.druckerei.pdf.colStatus')}</Text>
        </View>

        {people.map((p, i) => (
          <View key={p.id} style={i % 2 === 0 ? pdfStyles.listRow : pdfStyles.listRowAlt} wrap={false}>
            <Text style={pdfStyles.lNum}>{p.ticketNumber != null ? `#${p.ticketNumber}` : ''}</Text>
            <Text style={pdfStyles.lName}>{p.lastName}, {p.firstName}</Text>
            <Text style={pdfStyles.lGroup}>{p.assignedGroup ?? '—'}</Text>
            <Text style={pdfStyles.lRoom}>{p.assignedRoom ?? '—'}</Text>
            <Text style={pdfStyles.lCat}>{categories[p.participantCategoryId] ?? '—'}</Text>
            <Text style={pdfStyles.lType}>{p.characterType ?? '—'}</Text>
            <Text style={pdfStyles.lStatus}>{t(`public.myBooking.status.${p.status}`, { defaultValue: p.status })}</Text>
          </View>
        ))}
      </Page>
    </Document>
  )
}
