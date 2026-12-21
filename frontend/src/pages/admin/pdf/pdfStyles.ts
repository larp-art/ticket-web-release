import { StyleSheet } from '@react-pdf/renderer'

export const pdfStyles = StyleSheet.create({
  page: { padding: '1.5cm', fontFamily: 'Helvetica', fontSize: 11, color: '#111' },

  header: { borderBottomWidth: 2, borderBottomColor: '#111', paddingBottom: 6, marginBottom: 10 },
  headerRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-end' },
  headerTitle: { fontSize: 30, fontFamily: 'Helvetica-Bold' },
  headerArea: { fontSize: 11, color: '#555', marginTop: 2 },
  headerOccupancy: { fontSize: 13, color: '#444', marginBottom: 4 },
  headerSub: { fontSize: 7, color: '#888', textTransform: 'uppercase', letterSpacing: 0.8, marginTop: 3 },
  headerCount: { fontSize: 8, color: '#666' },

  personRow: { borderBottomWidth: 1, borderBottomColor: '#e0e0e0', paddingVertical: 7, paddingHorizontal: 4 },
  personRowAlt: { borderBottomWidth: 1, borderBottomColor: '#e0e0e0', paddingVertical: 7, paddingHorizontal: 4, backgroundColor: '#f5f5f5' },
  personName: { fontSize: 14, fontFamily: 'Helvetica-Bold' },
  personMeta: { fontSize: 9, color: '#777', marginTop: 1 },
  personTicket: { fontSize: 8, color: '#bbb' },

  footer: { marginTop: 'auto', borderTopWidth: 1, borderTopColor: '#ddd', paddingTop: 6, flexDirection: 'row', justifyContent: 'space-between' },
  footerText: { fontSize: 7, color: '#aaa' },

  tableHead: { flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: '#bbb', paddingBottom: 3, marginBottom: 2 },
  th: { fontSize: 7, color: '#666', textTransform: 'uppercase', letterSpacing: 0.5 },
  listRow: { flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: '#eee', paddingVertical: 4 },
  listRowAlt: { flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: '#eee', paddingVertical: 4, backgroundColor: '#f7f6f4' },
  lNum: { width: '6%', fontSize: 7, color: '#bbb', fontFamily: 'Helvetica' },
  lName: { width: '22%', fontSize: 8.5, fontFamily: 'Helvetica-Bold' },
  lGroup: { width: '17%', fontSize: 8.5, color: '#333' },
  lRoom: { width: '17%', fontSize: 8.5, color: '#444' },
  lCat: { width: '18%', fontSize: 8, color: '#555' },
  lType: { width: '14%', fontSize: 8, color: '#555' },
  lStatus: { width: '6%', fontSize: 8, color: '#555' },
})
