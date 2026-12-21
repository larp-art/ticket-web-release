import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import type { GalleryDetail } from '../types'

// Galerien mit Passwort (GalleriesController, GalleryAccess): Nach dem richtigen Passwort liefert der Server eine Freigabe,
// die der Browser für diese Galerie aufhebt (localStorage, so lange sie gilt) und bei jedem Abruf in X-Gallery-Key mitschickt.
// Meldet der Server trotz Freigabe "locked" (abgelaufen, Passwort geändert), wird sie vergessen und das Formular erscheint.

const KEY_HEADER = 'X-Gallery-Key'
const storageKey = (slug: string) => `gallery-key:${slug}`

function readKey(slug: string): string | null {
  try {
    const raw = localStorage.getItem(storageKey(slug))
    if (!raw) return null
    const { key, until } = JSON.parse(raw) as { key?: string; until?: number }
    if (!key || !until || until < Date.now()) { localStorage.removeItem(storageKey(slug)); return null }
    return key
  } catch {
    return null
  }
}

function storeKey(slug: string, key: string, validHours: number) {
  try {
    localStorage.setItem(storageKey(slug), JSON.stringify({ key, until: Date.now() + validHours * 3_600_000 }))
  } catch { /* privater Modus ohne Speicher: gilt dann nur bis zum Neuladen nicht */ }
}

function forgetKey(slug: string) {
  try { localStorage.removeItem(storageKey(slug)) } catch { /* nichts zu tun */ }
}

/** Galerie laden, mit gespeicherter Freigabe; `unlock` merkt sich eine neue Freigabe und lädt neu. */
export function useGallery(slug: string | undefined) {
  const [version, setVersion] = useState(0)
  const key = slug ? readKey(slug) : null
  const query = useQuery({
    queryKey: ['gallery', slug, key ?? '', version],
    queryFn: () => apiClient.get<GalleryDetail>(`/galleries/${slug}`, { headers: key ? { [KEY_HEADER]: key } : {} }).then(r => r.data),
    enabled: !!slug,
  })
  const staleKey = !!slug && !!key && query.data?.locked === true
  useEffect(() => {
    if (staleKey && slug) { forgetKey(slug); setVersion(v => v + 1) }
  }, [staleKey, slug])

  const unlock = (newKey: string, validHours: number) => {
    if (!slug) return
    storeKey(slug, newKey, validHours)
    setVersion(v => v + 1)
  }
  return { ...query, unlock }
}

/** Passwortabfrage einer gesperrten Galerie (Galerieseite und Block „Bildergalerie“). */
export function GalleryUnlockForm({ slug, onUnlocked, compact = false }: {
  slug: string
  onUnlocked: (key: string, validHours: number) => void
  compact?: boolean
}) {
  const { t } = useTranslation()
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!password || busy) return
    setBusy(true)
    setError(null)
    try {
      const res = await apiClient.post<{ key: string | null; validHours: number }>(`/galleries/${slug}/unlock`, { password })
      if (res.data.key) onUnlocked(res.data.key, res.data.validHours)
      else onUnlocked('', 0)
    } catch (err: unknown) {
      const status = (err as { response?: { status?: number } })?.response?.status
      setError(t(status === 403 ? 'public.galleryDetail.wrongPassword'
        : status === 429 ? 'public.galleryDetail.tooManyAttempts'
        : 'public.galleryDetail.unlockFailed'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form onSubmit={submit} data-gallery-lock
      className={`flex flex-col gap-3 max-w-[360px] ${compact ? '' : 'mx-auto my-8 p-6 bg-surface border border-border rounded-lg'}`}>
      <div className="flex items-center gap-2 text-content font-semibold">
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V7a4 4 0 0 1 8 0v4" />
        </svg>
        {t('public.galleryDetail.lockedTitle')}
      </div>
      <p className="m-0 text-muted text-[0.9rem]">{t('public.galleryDetail.lockedHint')}</p>
      <input type="password" value={password} onChange={e => setPassword(e.target.value)}
        name="gallery-password" autoComplete="off" aria-label={t('public.galleryDetail.passwordLabel')}
        placeholder={t('public.galleryDetail.passwordLabel')}
        className="w-full px-3 py-[0.6rem] bg-bg border border-border rounded text-content text-sm box-border" />
      <button type="submit" disabled={busy || !password}
        className={`py-[0.6rem] bg-red text-white border-0 rounded text-[0.95rem] font-bold ${busy || !password ? 'cursor-default opacity-70' : 'cursor-pointer'}`}>
        {busy ? t('public.galleryDetail.unlocking') : t('public.galleryDetail.unlock')}
      </button>
      {error && <p className="m-0 text-[#f66] text-sm" role="alert">{error}</p>}
    </form>
  )
}

/** Schloss-Platzhalter statt Titelbild in der Galerieliste. */
export function GalleryLockedCover() {
  return (
    <div className="w-full h-full flex items-center justify-center text-muted">
      <svg width="44" height="44" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V7a4 4 0 0 1 8 0v4" />
      </svg>
    </div>
  )
}
