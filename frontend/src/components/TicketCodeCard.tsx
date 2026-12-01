import { useState } from 'react'
import { useTranslation } from 'react-i18next'

export interface TicketCodeInfo {
  format: 'Qr' | 'Barcode' | 'QrAndBarcode'
  digits: string
  qrSvg?: string | null
  barcodeSvg?: string | null
  isPaid: boolean
}

interface TicketInfo {
  code: TicketCodeInfo
  ticketNumber?: number | null
  eventTitle: string
  eventDate: string
  name: string
  category?: string | null
  characterName?: string | null
}

// Ticketkennung unter "Meine Buchung": QR-Code und/oder Strichcode, wie die Orga es in der
// Check-In-Kachel eingestellt hat (SVGs kommen fertig vom Server, TicketCodeRenderer). Dazu das
// ganze Ticket als PDF zum Ausdrucken und als Bild fürs Handy — beides entsteht im Browser.
export default function TicketCodeCard(props: TicketInfo) {
  const { code, ticketNumber } = props
  const { t } = useTranslation()
  const [busy, setBusy] = useState<'pdf' | 'image' | null>(null)
  const [error, setError] = useState<string | null>(null)
  const fileBase = `ticket-${ticketNumber ?? 'larp'}`

  const texts = {
    ticketNumber: t('public.myBooking.ticketNumber'),
    hint: t('public.myBooking.ticketCodeHint'),
    unpaid: t('public.myBooking.ticketCodeUnpaid'),
  }

  const run = async (kind: 'pdf' | 'image', fn: () => Promise<void>) => {
    setBusy(kind)
    setError(null)
    try { await fn() } catch (e) {
      if ((e as Error)?.name !== 'AbortError') setError(t('public.myBooking.ticketExportFailed'))
    } finally { setBusy(null) }
  }

  const savePdf = () => run('pdf', async () => {
    const blob = await renderPdf(props, texts)
    downloadBlob(blob, `${fileBase}.pdf`)
  })

  const saveImage = () => run('image', async () => {
    const blob = await renderImage(props, texts)
    const file = new File([blob], `${fileBase}.png`, { type: 'image/png' })
    // Auf dem Handy über "Teilen" → "Bild sichern" direkt in die Fotos; sonst normaler Download
    if (navigator.canShare?.({ files: [file] })) {
      await navigator.share({ files: [file], title: props.eventTitle })
    } else {
      downloadBlob(blob, file.name)
    }
  })

  const btn = "px-3 py-[0.5rem] bg-transparent border border-border rounded text-[0.9rem] cursor-pointer text-content disabled:opacity-60"

  return (
    <div className="mt-5 pt-5 border-t border-border text-center">
      <p className="font-semibold mb-1">{t('public.myBooking.ticketCodeTitle')}</p>
      <p className="text-muted text-[0.85rem] mb-3">{texts.hint}</p>
      {!code.isPaid && <p className="text-[0.85rem] mb-3" style={{ color: '#a06000' }}>{texts.unpaid}</p>}
      <div className="inline-flex flex-col items-center gap-3 bg-white p-4 rounded max-w-full box-border">
        {code.qrSvg && <div className="w-[220px] max-w-full aspect-square [&>svg]:w-full [&>svg]:h-full" dangerouslySetInnerHTML={{ __html: code.qrSvg }} />}
        {code.barcodeSvg && <div className="w-[320px] max-w-full h-[90px] [&>svg]:w-full [&>svg]:h-full" dangerouslySetInnerHTML={{ __html: code.barcodeSvg }} />}
        {ticketNumber != null && <span className="text-black text-[1.05rem]">{texts.ticketNumber} <strong>#{ticketNumber}</strong></span>}
      </div>
      <div className="flex gap-2 justify-center flex-wrap mt-3">
        <button type="button" className={btn} onClick={savePdf} disabled={busy !== null}>
          {busy === 'pdf' ? t('public.myBooking.ticketExporting') : t('public.myBooking.ticketPdf')}
        </button>
        <button type="button" className={btn} onClick={saveImage} disabled={busy !== null}>
          {busy === 'image' ? t('public.myBooking.ticketExporting') : t('public.myBooking.ticketImage')}
        </button>
      </div>
      <p className="text-muted text-[0.78rem] mt-2 mb-0">{t('public.myBooking.ticketImageHint')}</p>
      {error && <p className="text-[0.85rem] text-[#f66] mt-2 mb-0">{error}</p>}
    </div>
  )
}

type Texts = { ticketNumber: string; hint: string; unpaid: string }

const ACCENT = '#8b0000'

function downloadBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = fileName
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 10_000)
}

async function loadSvg(svg: string): Promise<HTMLImageElement> {
  const img = new Image()
  img.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`
  await img.decode()
  return img
}

// Code als PNG in ganzzahliger Vergrößerung — so bleiben die Module scharf und scannbar
async function codePng(svg: string, minWidth: number): Promise<{ url: string; width: number; height: number }> {
  const img = await loadSvg(svg)
  const scale = Math.max(1, Math.ceil(minWidth / img.width))
  const canvas = document.createElement('canvas')
  canvas.width = img.width * scale
  canvas.height = img.height * scale
  const ctx = canvas.getContext('2d')!
  ctx.imageSmoothingEnabled = false
  ctx.drawImage(img, 0, 0, canvas.width, canvas.height)
  return { url: canvas.toDataURL('image/png'), width: canvas.width, height: canvas.height }
}

async function renderPdf(p: TicketInfo, texts: Texts): Promise<Blob> {
  const { jsPDF } = await import('jspdf')
  const doc = new jsPDF({ unit: 'mm', format: 'a4' })
  const pageW = 210
  const margin = 20
  const width = pageW - 2 * margin
  let y = margin

  doc.setFillColor(ACCENT)
  doc.rect(margin, y, width, 4, 'F')
  y += 14

  doc.setFont('helvetica', 'bold')
  doc.setFontSize(20)
  const title = doc.splitTextToSize(p.eventTitle, width) as string[]
  doc.text(title, margin, y)
  y += title.length * 8
  doc.setFont('helvetica', 'normal')
  doc.setFontSize(12)
  doc.setTextColor(90)
  doc.text(p.eventDate, margin, y)
  y += 12

  doc.setTextColor(0)
  doc.setFont('helvetica', 'bold')
  doc.setFontSize(16)
  doc.text(p.name, margin, y)
  y += 7
  doc.setFont('helvetica', 'normal')
  doc.setFontSize(12)
  for (const line of [p.category, p.characterName].filter(Boolean) as string[]) {
    doc.text(line, margin, y)
    y += 6
  }
  y += 6

  if (p.code.qrSvg) {
    const qr = await codePng(p.code.qrSvg, 600)
    const size = 75
    doc.addImage(qr.url, 'PNG', (pageW - size) / 2, y, size, size, undefined, 'FAST')
    y += size + 6
  }
  if (p.code.barcodeSvg) {
    const bar = await codePng(p.code.barcodeSvg, 1200)
    const w = 130
    const h = Math.min(32, (bar.height / bar.width) * w)
    doc.addImage(bar.url, 'PNG', (pageW - w) / 2, y, w, h, undefined, 'FAST')
    y += h + 8
  }

  if (p.ticketNumber != null) {
    doc.setFontSize(16)
    doc.text(`${texts.ticketNumber} #${p.ticketNumber}`, pageW / 2, y, { align: 'center' })
    y += 10
  }
  if (!p.code.isPaid) {
    doc.setFontSize(11)
    doc.setTextColor(160, 96, 0)
    const lines = doc.splitTextToSize(texts.unpaid, width) as string[]
    doc.text(lines, pageW / 2, y, { align: 'center' })
    y += lines.length * 5 + 4
  }
  doc.setFontSize(10)
  doc.setTextColor(110)
  doc.text(doc.splitTextToSize(texts.hint, width) as string[], pageW / 2, y, { align: 'center' })

  return doc.output('blob')
}

// Ticket als hochkantes Bild (Handy-Format), mit allen Angaben
async function renderImage(p: TicketInfo, texts: Texts): Promise<Blob> {
  const W = 1080
  const pad = 70
  const inner = W - 2 * pad
  const font = (size: number, bold = false) => `${bold ? 'bold ' : ''}${size}px system-ui, -apple-system, "Segoe UI", Roboto, Arial, sans-serif`
  const qr = p.code.qrSvg ? await loadSvg(p.code.qrSvg) : null
  const bar = p.code.barcodeSvg ? await loadSvg(p.code.barcodeSvg) : null

  const measure = document.createElement('canvas').getContext('2d')!
  const wrap = (text: string, f: string) => {
    measure.font = f
    const lines: string[] = []
    let line = ''
    for (const word of text.split(/\s+/)) {
      const next = line ? `${line} ${word}` : word
      if (measure.measureText(next).width > inner && line) { lines.push(line); line = word } else line = next
    }
    if (line) lines.push(line)
    return lines
  }

  const titleLines = wrap(p.eventTitle, font(56, true))
  const details = [p.category, p.characterName].filter(Boolean) as string[]
  const hintLines = wrap(texts.hint, font(30))
  const unpaidLines = p.code.isPaid ? [] : wrap(texts.unpaid, font(32))
  // Ganzzahlige Vergrößerung der Module — ungleich breite Balken lesen Scanner schlechter
  const qrScale = qr ? Math.max(1, Math.floor(760 / qr.width)) : 1
  const qrSize = qr ? qr.width * qrScale : 0
  const barScale = bar ? Math.max(1, Math.floor(inner / bar.width)) : 1
  const barW = bar ? bar.width * barScale : 0
  const barH = 240

  // Höhe vorab berechnen
  const headerH = 60 + titleLines.length * 68 + 56 + 40
  let H = headerH + 60 + 64 + details.length * 48 + 40
  if (qr) H += qrSize + 40
  if (bar) H += barH + 40
  if (p.ticketNumber != null) H += 80
  H += unpaidLines.length * 44 + hintLines.length * 40 + 80

  const canvas = document.createElement('canvas')
  canvas.width = W
  canvas.height = H
  const ctx = canvas.getContext('2d')!
  ctx.fillStyle = '#fff'
  ctx.fillRect(0, 0, W, H)
  ctx.textBaseline = 'top'

  ctx.fillStyle = ACCENT
  ctx.fillRect(0, 0, W, headerH)
  ctx.fillStyle = '#fff'
  let y = 60
  ctx.font = font(56, true)
  for (const l of titleLines) { ctx.fillText(l, pad, y); y += 68 }
  ctx.font = font(36)
  ctx.fillText(p.eventDate, pad, y + 8)
  y = headerH + 60

  ctx.fillStyle = '#111'
  ctx.font = font(52, true)
  ctx.fillText(p.name, pad, y, inner)
  y += 64
  ctx.font = font(36)
  ctx.fillStyle = '#444'
  for (const d of details) { ctx.fillText(d, pad, y, inner); y += 48 }
  y += 40

  ctx.imageSmoothingEnabled = false
  if (qr) { ctx.drawImage(qr, (W - qrSize) / 2, y, qrSize, qrSize); y += qrSize + 40 }
  if (bar) { ctx.drawImage(bar, (W - barW) / 2, y, barW, barH); y += barH + 40 }

  ctx.textAlign = 'center'
  if (p.ticketNumber != null) {
    ctx.fillStyle = '#111'
    ctx.font = font(48, true)
    ctx.fillText(`${texts.ticketNumber} #${p.ticketNumber}`, W / 2, y)
    y += 80
  }
  ctx.fillStyle = '#a06000'
  ctx.font = font(32)
  for (const l of unpaidLines) { ctx.fillText(l, W / 2, y); y += 44 }
  ctx.fillStyle = '#777'
  ctx.font = font(30)
  for (const l of hintLines) { ctx.fillText(l, W / 2, y); y += 40 }

  return await new Promise<Blob>((resolve, reject) =>
    canvas.toBlob(b => (b ? resolve(b) : reject(new Error('toBlob'))), 'image/png'))
}
