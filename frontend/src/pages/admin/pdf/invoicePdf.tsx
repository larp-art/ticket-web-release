import { pdf } from '@react-pdf/renderer'
import i18n from 'i18next'
import { uiLocale } from '../../../utils/format'
import { InvoiceDocument } from './InvoiceDocument'
import type { InvoiceData } from './types'

// Logo als Data-URL laden — nur PNG/JPEG (mehr kann @react-pdf nicht einbetten). Klappt das nicht
// (SVG, anderer Server ohne CORS, Datei weg), entsteht der Beleg ohne Logo.
async function loadLogo(url: string | null): Promise<string | null> {
  if (!url) return null
  try {
    const res = await fetch(url)
    if (!res.ok) return null
    const blob = await res.blob()
    if (!['image/png', 'image/jpeg'].includes(blob.type)) return null
    return await new Promise<string | null>(resolve => {
      const reader = new FileReader()
      reader.onload = () => resolve(typeof reader.result === 'string' ? reader.result : null)
      reader.onerror = () => resolve(null)
      reader.readAsDataURL(blob)
    })
  } catch {
    return null
  }
}

function fileName(data: InvoiceData) {
  const base = data.kind === 'invoice'
    ? i18n.t('admin.invoicePdf.fileInvoice', { number: data.invoiceNumber ?? '' })
    : i18n.t('admin.invoicePdf.fileReceipt', { number: data.ticketNumber ?? data.recipient.name })
  return `${base.replace(/[^\w.-]+/g, '_')}.pdf`
}

// Erzeugt das PDF im Browser und lädt es herunter (wie die Druckvorlagen in DruckereiPage) — in der Sprache der Oberfläche
export async function downloadInvoicePdf(data: InvoiceData) {
  const logo = await loadLogo(data.logoUrl)
  const blob = await pdf(<InvoiceDocument data={data} logo={logo} t={i18n.t.bind(i18n)} locale={uiLocale()} />).toBlob()
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = fileName(data)
  a.click()
  URL.revokeObjectURL(url)
}
