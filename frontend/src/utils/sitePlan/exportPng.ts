import i18n from 'i18next'

// Plan als PNG: das fertige <svg> samt eingebettetem Hintergrundbild auf eine Leinwand zeichnen.

async function toDataUrl(url: string): Promise<string> {
  const res = await fetch(url)
  if (!res.ok) throw new Error(i18n.t('admin.sitePlan.imageNotLoadedStatus', { status: res.status }))
  const blob = await res.blob()
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => resolve(reader.result as string)
    reader.onerror = () => reject(reader.error)
    reader.readAsDataURL(blob)
  })
}

/** pixelWidth = Breite des Bildes, die Höhe ergibt sich aus der viewBox. */
export async function svgToPng(svg: SVGSVGElement, pixelWidth: number): Promise<Blob> {
  const copy = svg.cloneNode(true) as SVGSVGElement
  const { width, height } = svg.viewBox.baseVal
  const w = Math.round(pixelWidth), h = Math.round(pixelWidth * height / width)
  copy.setAttribute('xmlns', 'http://www.w3.org/2000/svg')
  copy.setAttribute('width', String(w))
  copy.setAttribute('height', String(h))
  copy.removeAttribute('style')
  // Als Bild geladene SVGs dürfen nichts nachladen: Hintergrundbild mitliefern
  for (const image of copy.querySelectorAll('image')) {
    const href = image.getAttribute('href')
    if (href && !href.startsWith('data:')) image.setAttribute('href', await toDataUrl(href))
  }

  const url = URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(copy)], { type: 'image/svg+xml' }))
  try {
    const img = new Image()
    img.src = url
    await img.decode()
    const canvas = document.createElement('canvas')
    canvas.width = w
    canvas.height = h
    const ctx = canvas.getContext('2d')!
    ctx.fillStyle = '#ffffff'
    ctx.fillRect(0, 0, w, h)
    ctx.drawImage(img, 0, 0, w, h)
    return await new Promise((resolve, reject) => canvas.toBlob(b => b ? resolve(b) : reject(new Error(i18n.t('admin.sitePlan.pngFailed'))), 'image/png'))
  } finally {
    URL.revokeObjectURL(url)
  }
}

export function downloadBlob(blob: Blob, name: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = name
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 10_000)
}
