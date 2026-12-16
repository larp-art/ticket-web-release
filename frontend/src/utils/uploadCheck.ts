import type { TFunction } from 'i18next'
import { bodyErrorText } from './errorText'
import { formatMb } from './imageUpload'

// Grenzen wie auf dem Server: 20 MB je Anfrage ([RequestSizeLimit(20_000_000)], etwas Luft für das Formular) und die Maße aus
// ImageDecoding. Hier geprüft, damit der Grund schon bei der Auswahl dasteht und nichts umsonst hochgeladen wird.
export const MAX_IMAGE_UPLOAD_MB = 19
const MAX_PIXELS = 40_000_000
const MAX_SIDE = 16_384
const IMAGE_EXTENSIONS = ['jpg', 'jpeg', 'png', 'gif', 'webp']

/** Hinweis unter einem Bild-Upload, welche Bilder möglich sind */
export const imageUploadHint = (t: TFunction) => t('upload.imageHint', { mb: MAX_IMAGE_UPLOAD_MB, megapixels: MAX_PIXELS / 1_000_000 })

const isImageName = (name: string) => IMAGE_EXTENSIONS.includes(name.split('.').pop()?.toLowerCase() ?? '')

/**
 * Warum sich ein Bild nicht hochladen lässt, null = geht. Mit otherFiles sind auch andere Dateien erlaubt (z. B. PDF in der
 * Mediathek), für die nur die Größe zählt. Kann der Browser das Bild nicht öffnen, entscheidet der Server.
 */
export async function uploadProblem(file: File, t: TFunction, { otherFiles = false } = {}): Promise<string | null> {
  const image = isImageName(file.name)
  if (!image && !otherFiles) return t('upload.unsupportedImage', { name: file.name })
  if (file.size > MAX_IMAGE_UPLOAD_MB * 1024 * 1024)
    return t('upload.fileTooLarge', { name: file.name, size: formatMb(file.size), max: MAX_IMAGE_UPLOAD_MB })
  const size = image ? await imageSize(file) : null
  if (size && (size.width > MAX_SIDE || size.height > MAX_SIDE || size.width * size.height > MAX_PIXELS))
    return t('upload.tooManyPixels', { name: file.name, width: size.width, height: size.height, megapixels: MAX_PIXELS / 1_000_000, side: MAX_SIDE })
  return null
}

function imageSize(file: File): Promise<{ width: number; height: number } | null> {
  return new Promise(resolve => {
    const url = URL.createObjectURL(file)
    const image = new Image()
    const done = (size: { width: number; height: number } | null) => { URL.revokeObjectURL(url); resolve(size) }
    image.onload = () => done({ width: image.naturalWidth, height: image.naturalHeight })
    image.onerror = () => done(null)
    image.src = url
  })
}

/** Grund eines fehlgeschlagenen Uploads: die Meldung des Servers, bei zu großen Dateien auch ohne sie (413 vom Proxy), sonst fallback */
export function uploadErrorText(err: unknown, t: TFunction, fallback: string): string {
  const res = (err as { response?: { status?: number; data?: unknown } } | null | undefined)?.response
  return bodyErrorText(res?.data) ?? bodyErrorText({ error: res?.data }) ?? (res?.status === 413 ? t('upload.requestTooLarge') : fallback)
}
