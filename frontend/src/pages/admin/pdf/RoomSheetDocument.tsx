import { Document, Page, Text, View } from '@react-pdf/renderer'
import type { TFunction } from 'i18next'
import { pdfStyles } from './pdfStyles'
import type { PrintRegistration } from './types'

interface Props {
  eventTitle: string
  rooms: { name: string; area: string | null; people: PrintRegistration[]; capacity: number | null }[]
  categories: Record<string, string>
  /** @react-pdf zeichnet außerhalb des React-Baums: Übersetzung hereinreichen */
  t: TFunction
}

export function RoomSheetDocument({ eventTitle, rooms, categories, t }: Props) {
  return (
    <Document>
      {rooms.map(({ name, area, people, capacity }, pageIdx) => {
        const occupancy = capacity != null
          ? t('admin.druckerei.pdf.occupancy', { people: people.length, capacity })
          : t('admin.druckerei.personCount', { count: people.length })
        return (
          <Page key={name} size="A4" style={pdfStyles.page}>
            <View style={pdfStyles.header}>
              <View style={pdfStyles.headerRow}>
                <View>
                  <Text style={pdfStyles.headerTitle}>{name}</Text>
                  {area && <Text style={pdfStyles.headerArea}>{area}</Text>}
                </View>
                <Text style={pdfStyles.headerOccupancy}>{occupancy}</Text>
              </View>
              <Text style={pdfStyles.headerSub}>{eventTitle}</Text>
            </View>

            {people.map((p, i) => {
              const meta = [p.assignedGroup, categories[p.participantCategoryId], p.characterName]
                .filter(Boolean).join('  ·  ')
              return (
                <View key={p.id} style={i % 2 === 0 ? pdfStyles.personRow : pdfStyles.personRowAlt} wrap={false}>
                  <View style={{ flexDirection: 'row', alignItems: 'baseline', gap: 6 }}>
                    {p.ticketNumber != null && <Text style={pdfStyles.personTicket}>#{p.ticketNumber}</Text>}
                    <Text style={pdfStyles.personName}>{p.lastName}, {p.firstName}</Text>
                  </View>
                  {meta ? <Text style={pdfStyles.personMeta}>{meta}</Text> : null}
                </View>
              )
            })}

            <View style={pdfStyles.footer}>
              <Text style={pdfStyles.footerText}>{eventTitle}{area ? ` · ${area}` : ''}</Text>
              <Text style={pdfStyles.footerText}>{pageIdx + 1} / {rooms.length}</Text>
            </View>
          </Page>
        )
      })}
    </Document>
  )
}
