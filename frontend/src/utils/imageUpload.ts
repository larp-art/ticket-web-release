import { formatNumber } from './format'
// Bilder vor dem Hochladen vorbereiten: große Fotos (z. B. direkt vom Handy, oft 5–15 MB) werden im Browser auf
// höchstens 1920 px verkleinert und als JPEG gespeichert. Der Server verkleinert ohnehin auf 1920 px
// (ImageOptimizer) — so geht nichts verloren, der Upload ist aber viel kleiner und scheitert nicht am Limit.

export const MAX_IMAGE_BYTES = 15 * 1024 * 1024
const MAX_DIMENSION = 1920
const SHRINK_ABOVE_BYTES = 1.5 * 1024 * 1024
const ALLOWED_TYPES = ['image/jpeg', 'image/png', 'image/gif', 'image/webp']

export type ImagePrepError = 'unsupported' | 'unreadable' | 'tooLarge'

export class ImagePrepFailure extends Error {
  constructor(public reason: ImagePrepError, public sizeMb?: string) { super(reason) }
}

export const formatMb = (bytes: number) => formatNumber(bytes / 1024 / 1024, { minimumFractionDigits: 1, maximumFractionDigits: 1 })

export async function prepareImage(file: File): Promise<File> {
  const ext = file.name.split('.').pop()?.toLowerCase() ?? ''
  const typeOk = ALLOWED_TYPES.includes(file.type) || ['jpg', 'jpeg', 'png', 'gif', 'webp'].includes(ext)
  // GIFs bleiben unverändert (Animation); alles andere wird bei Bedarf verkleinert.
  if (file.type === 'image/gif' || ext === 'gif') return checkSize(file)

  let bitmap: ImageBitmap
  try {
    bitmap = await createImageBitmap(file)
  } catch {
    // z. B. HEIC vom iPhone in einem Browser, der es nicht lesen kann
    throw new ImagePrepFailure(typeOk ? 'unreadable' : 'unsupported')
  }

  try {
    const largest = Math.max(bitmap.width, bitmap.height)
    if (typeOk && file.size <= SHRINK_ABOVE_BYTES && largest <= MAX_DIMENSION) return checkSize(file)

    const scale = Math.min(1, MAX_DIMENSION / largest)
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    const ctx = canvas.getContext('2d')
    if (!ctx) return checkSize(file)
    ctx.fillStyle = '#fff' // transparente PNGs bekommen weißen statt schwarzen Hintergrund
    ctx.fillRect(0, 0, canvas.width, canvas.height)
    ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    const blob = await new Promise<Blob | null>(resolve => canvas.toBlob(resolve, 'image/jpeg', 0.85))
    if (!blob) return checkSize(file)
    const name = file.name.replace(/\.[^.]+$/, '') + '.jpg'
    return checkSize(new File([blob], name, { type: 'image/jpeg' }))
  } finally {
    bitmap.close()
  }
}

function checkSize(file: File): File {
  if (file.size > MAX_IMAGE_BYTES) throw new ImagePrepFailure('tooLarge', formatMb(file.size))
  return file
}
