import { useEffect, useEffectEvent, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'

// Ticketcode mit der Kamera des Geräts lesen (QR-Code oder Strichcode Code128), für den Check-In im Browser, z. B. am
// iPhone, für das es die Check-In-App nicht gibt. Die Bibliothek wird erst beim Öffnen geladen. Die Kamera gibt der Browser
// nur über https (oder localhost) und nach Zustimmung frei.

/** Wahr = Code angenommen, der Scanner schließt. Falsch = unbekannter Code, es wird weiter gescannt. */
type OnCode = (digits: string) => boolean

export default function CameraScanner({ onCode, onClose }: { onCode: OnCode; onClose: () => void }) {
  const { t } = useTranslation()
  const video = useRef<HTMLVideoElement>(null)
  // Die Kamera startet genau einmal je Öffnen: neue onCode/onClose der Elternseite (bei jedem Rendern) gelten sofort,
  // ohne den Scanner neu zu starten
  const acceptCode = useEffectEvent((digits: string) => onCode(digits))
  const close = useEffectEvent(() => onClose())
  // Übersetzungsschlüssel des Fehlers, übersetzt erst beim Anzeigen
  const [error, setError] = useState<string | null>(null)
  const [unknown, setUnknown] = useState(false)
  const [ready, setReady] = useState(false)

  useEffect(() => {
    let stopped = false
    let stop: (() => void) | null = null
    let lastRejected = ''
    let rejectedTimer: ReturnType<typeof setTimeout> | undefined

    const start = async () => {
      if (!navigator.mediaDevices?.getUserMedia) return setError('admin.eventCheckIn.scan.unsupported')
      try {
        const [{ BrowserMultiFormatReader }, { BarcodeFormat, DecodeHintType }] = await Promise.all([
          import('@zxing/browser'), import('@zxing/library'),
        ])
        if (stopped || !video.current) return
        const hints = new Map<number, unknown>([
          [DecodeHintType.POSSIBLE_FORMATS, [BarcodeFormat.QR_CODE, BarcodeFormat.CODE_128]],
        ])
        const reader = new BrowserMultiFormatReader(hints as never, { delayBetweenScanAttempts: 120 })
        const controls = await reader.decodeFromConstraints(
          { audio: false, video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } } },
          video.current,
          result => {
            if (stopped || !result) return
            const digits = result.getText().replace(/\s/g, '')
            if (digits === lastRejected) return
            if (/^\d{40}$/.test(digits) && acceptCode(digits)) {
              stopped = true
              controls.stop()
              return
            }
            // Fremder Code: kurz melden, denselben Code nicht bei jedem Bild erneut
            lastRejected = digits
            setUnknown(true)
            clearTimeout(rejectedTimer)
            rejectedTimer = setTimeout(() => { lastRejected = ''; setUnknown(false) }, 2500)
          })
        if (stopped) return controls.stop()
        stop = () => controls.stop()
        setReady(true)
      } catch (err) {
        if (stopped) return
        const name = err instanceof DOMException ? err.name : ''
        setError(name === 'NotAllowedError' || name === 'SecurityError' ? 'admin.eventCheckIn.scan.denied'
          : name === 'NotFoundError' || name === 'OverconstrainedError' ? 'admin.eventCheckIn.scan.noCamera'
          : 'admin.eventCheckIn.scan.failed')
      }
    }
    void start()

    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') close() }
    window.addEventListener('keydown', onKey)
    return () => {
      stopped = true
      clearTimeout(rejectedTimer)
      stop?.()
      window.removeEventListener('keydown', onKey)
    }
  }, [])

  return (
    <div role="dialog" aria-modal="true" aria-label={t('admin.eventCheckIn.scan.title')} data-camera-scanner
      onClick={e => { if (e.target === e.currentTarget) onClose() }}
      className="fixed inset-0 z-1000 bg-[color:rgba(0,0,0,0.85)] flex items-center justify-center p-4">
      <div className="w-full max-w-[560px] bg-[#141414] border border-[#2a2a2a] rounded-[10px] p-4 text-[#e8e8e8]">
        <div className="flex items-center gap-4 mb-3">
          <strong className="text-[length:1rem]">{t('admin.eventCheckIn.scan.title')}</strong>
          <button onClick={onClose}
            className="ml-auto py-[0.4rem] px-[0.9rem] rounded-[6px] text-[length:0.85rem] cursor-pointer bg-[#333333] border border-[#444444] text-[#e8e8e8]">
            {t('admin.eventCheckIn.scan.close')}
          </button>
        </div>
        {error
          ? <p role="alert" className="text-[#e57373] text-[length:0.9rem] my-4 mx-0">{t(error)}</p>
          : (
            <>
              {/* playsInline + muted: sonst öffnet iOS das Bild im Vollbild bzw. startet es nicht von selbst */}
              <video ref={video} playsInline muted autoPlay
                className="w-full aspect-[4/3] object-cover bg-black rounded-[8px] block" />
              <p role="status" className="text-[length:0.85rem] mt-3 mx-0 mb-0" style={{ color: unknown ? '#e6a700' : '#999999' }}>
                {unknown ? t('admin.eventCheckIn.scan.unknown') : ready ? t('admin.eventCheckIn.scan.hint') : t('admin.eventCheckIn.scan.starting')}
              </p>
            </>
          )}
      </div>
    </div>
  )
}
