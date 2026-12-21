import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { ApiError } from '../../types'

// Download der DSGVO-Auskunft über den Link aus der Mail (/meine-daten#<token>, angefordert auf "Meine Buchung").
// Das Token steht im Fragment, damit es nicht in Server-Logs landet, und geht erst auf Klick per POST an die API —
// so verbrauchen Link-Vorschauen der Mailprogramme den einmaligen Link nicht.
export default function MeineDatenPage() {
  const { t } = useTranslation()
  const [token] = useState(() => decodeURIComponent(window.location.hash.replace(/^#/, '')).trim())
  const [state, setState] = useState<'idle' | 'loading' | 'done' | 'invalid' | 'error'>(token ? 'idle' : 'invalid')

  async function download() {
    setState('loading')
    try {
      const res = await apiClient.post('/ticket-portal/data-export/download', { token }, { responseType: 'blob' })
      const disposition = String(res.headers['content-disposition'] ?? '')
      const name = /filename="?([^";]+)"?/.exec(disposition)?.[1] ?? t('public.myBooking.fileDataExport')
      const url = URL.createObjectURL(res.data as Blob)
      const a = document.createElement('a')
      a.href = url
      a.download = name
      a.click()
      URL.revokeObjectURL(url)
      setState('done')
    } catch (e: unknown) {
      const status = (e as ApiError).response?.status
      setState(status === 404 || status === 400 ? 'invalid' : 'error')
    }
  }

  return (
    <div className="max-w-[620px] mx-auto mt-16 px-6 pb-16">
      <Link to="/meine-buchung" className="text-muted text-sm">← {t('public.myBooking.toMyBooking')}</Link>
      <h1 className="font-heading mt-3 mb-4 text-[length:clamp(1.6rem,4vw,2.2rem)]!">
        {t('public.myBooking.dataPageTitle')}
      </h1>
      {state === 'invalid' ? (
        <p className="text-sm text-[#f66]">{token ? t('public.myBooking.dataLinkInvalid') : t('public.myBooking.dataLinkMissing')}</p>
      ) : (
        <>
          <p className="text-sm text-muted mb-4">{t('public.myBooking.dataPageIntro')}</p>
          <button onClick={download} disabled={state === 'loading' || state === 'done'}
            className="px-5 py-[0.6rem] bg-[#8b0000] border-0 rounded text-white text-sm font-semibold cursor-pointer disabled:opacity-60">
            {state === 'loading' ? t('public.myBooking.dataDownloading') : t('public.myBooking.dataDownload')}
          </button>
          {state === 'done' && <p className="text-sm mt-3 text-[#1a7a1a]">{t('public.myBooking.dataDownloaded')}</p>}
          {state === 'error' && <p className="text-sm mt-3 text-[#f66]">{t('public.myBooking.dataFailed')}</p>}
        </>
      )}
    </div>
  )
}
