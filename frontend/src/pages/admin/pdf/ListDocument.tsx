import { Document, Page, Text, View } from '@react-pdf/renderer'
import { pdfStyles } from './pdfStyles'
import type { Registration } from './types'
import { STATUS_LABELS } from './types'

interface Props {
  eventTitle: string
  listTitle: string
  people: Registration[]
  categories: Record<string, string>
}

export function ListDocument({ eventTitle, listTitle, people, categories }: Props) {
  return (
    <Document>
      <Page size="A4" style={pdfStyles.page}>
        <View style={pdfStyles.header}>
          <Text style={pdfStyles.headerSub}>{eventTitle}</Text>
          <Text style={{ ...pdfStyles.headerTitle, fontSize: 16 }}>{listTitle}</Text>
          <Text style={pdfStyles.headerCount}>{people.length} Personen</Text>
        </View>

        <View style={pdfStyles.tableHead}>
          <Text style={{ ...pdfStyles.th, width: '6%' }}>#</Text>
          <Text style={{ ...pdfStyles.th, width: '22%' }}>Name</Text>
          <Text style={{ ...pdfStyles.th, width: '17%' }}>Gruppe</Text>
          <Text style={{ ...pdfStyles.th, width: '17%' }}>Zimmer</Text>
          <Text style={{ ...pdfStyles.th, width: '18%' }}>Kategorie</Text>
          <Text style={{ ...pdfStyles.th, width: '14%' }}>Charakter-typ</Text>
          <Text style={{ ...pdfStyles.th, width: '6%' }}>Status</Text>
        </View>

        {people.map((p, i) => (
          <View key={p.id} style={i % 2 === 0 ? pdfStyles.listRow : pdfStyles.listRowAlt} wrap={false}>
            <Text style={pdfStyles.lNum}>{p.ticketNumber != null ? `#${p.ticketNumber}` : ''}</Text>
            <Text style={pdfStyles.lName}>{p.lastName}, {p.firstName}</Text>
            <Text style={pdfStyles.lGroup}>{p.assignedGroup ?? '—'}</Text>
            <Text style={pdfStyles.lRoom}>{p.assignedRoom ?? '—'}</Text>
            <Text style={pdfStyles.lCat}>{categories[p.participantCategoryId] ?? '—'}</Text>
            <Text style={pdfStyles.lType}>{p.characterType ?? '—'}</Text>
            <Text style={pdfStyles.lStatus}>{STATUS_LABELS[p.status] ?? p.status}</Text>
          </View>
        ))}
      </Page>
    </Document>
  )
}
