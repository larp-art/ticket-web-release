import { useState, useEffect, useRef } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { uploadErrorText } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import SocialLinksBar from '../../components/SocialLinksBar'
import MediaPickerModal from '../../components/MediaPickerModal'
import type { SocialLink, SocialPlatform } from '../../types/blocks'
import { inpCls, btnCls } from './settingsShared'

function uuid(): string {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
    const r = Math.random() * 16 | 0
    return (c === 'x' ? r : (r & 0x3 | 0x8)).toString(16)
  })
}

const PLATFORM_KEYS = ['facebook', 'instagram', 'threads', 'discord', 'email', 'custom'] as const

export default function SettingsWebsitePage() {
  const { t } = useTranslation()
  const qc = useQueryClient()

  const [siteName, setSiteName] = useState('')
  const [navbarLogoUrl, setNavbarLogoUrl] = useState('')
  const [footerLogoUrl, setFooterLogoUrl] = useState('')
  const [faviconUrl, setFaviconUrl] = useState('')
  const [showNavPicker, setShowNavPicker] = useState(false)
  const [showFooterPicker, setShowFooterPicker] = useState(false)
  const [showFaviconPicker, setShowFaviconPicker] = useState(false)
  const faviconFileRef = useRef<HTMLInputElement>(null)
  const [faviconUploading, setFaviconUploading] = useState(false)
  const [faviconUploadError, setFaviconUploadError] = useState<string | null>(null)

  const { data: brandingData } = useQuery({
    queryKey: ['branding'],
    queryFn: () => apiClient.get<{ siteName?: string; navbarLogoUrl?: string; footerLogoUrl?: string; faviconUrl?: string }>('/settings/branding').then(r => r.data),
  })

  useEffect(() => {
    if (brandingData) {
      setSiteName(brandingData.siteName ?? '')
      setNavbarLogoUrl(brandingData.navbarLogoUrl ?? '')
      setFooterLogoUrl(brandingData.footerLogoUrl ?? '')
      setFaviconUrl(brandingData.faviconUrl ?? '')
    }
  }, [brandingData])

  const saveBrandingMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/branding', {
      siteName: siteName || null,
      navbarLogoUrl: navbarLogoUrl || null,
      footerLogoUrl: footerLogoUrl || null,
      faviconUrl: faviconUrl || null,
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['branding'] }),
  })

  async function handleFaviconUpload(e: React.ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    if (!file) return
    setFaviconUploadError(null)
    setFaviconUploading(true)
    try {
      const form = new FormData()
      form.append('file', file)
      const { data } = await apiClient.post<{ faviconUrl: string }>('/settings/favicon', form, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
      setFaviconUrl(data.faviconUrl)
    } catch (err) {
      setFaviconUploadError(uploadErrorText(err, t, t('admin.settings.faviconUploadFailed')))
    } finally {
      setFaviconUploading(false)
      if (faviconFileRef.current) faviconFileRef.current.value = ''
    }
  }

  const { data: siteData } = useQuery({
    queryKey: ['site-settings'],
    queryFn: () => apiClient.get<{ siteUrl: string }>('/settings/site').then(r => r.data),
  })
  const [siteUrl, setSiteUrl] = useState('')

  useEffect(() => {
    if (siteData) setSiteUrl(siteData.siteUrl ?? '')
  }, [siteData])

  const saveSiteUrlMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/site', { siteUrl }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['site-settings'] }),
  })

  const [gaId, setGaId] = useState('')
  const { data: analyticsData } = useQuery({
    queryKey: ['analytics-settings'],
    queryFn: () => apiClient.get<{ googleAnalyticsId: string | null }>('/settings/analytics').then(r => r.data),
  })

  useEffect(() => {
    if (analyticsData) setGaId(analyticsData.googleAnalyticsId ?? '')
  }, [analyticsData])

  const saveAnalyticsMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/analytics', { googleAnalyticsId: gaId || null }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['analytics-settings'] }),
  })

  const [links, setLinks] = useState<SocialLink[]>([])
  const { data, isLoading } = useQuery({
    queryKey: ['social-links'],
    queryFn: () => apiClient.get<SocialLink[]>('/settings/social').then(r => r.data),
  })

  useEffect(() => {
    if (data) setLinks(data)
  }, [data])

  const saveMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/social', links),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['social-links'] }),
  })

  function addLink() {
    setLinks(l => [...l, { id: uuid(), platform: 'facebook' as SocialPlatform, url: '', label: '' }])
  }
  function updateLink(id: string, patch: Partial<SocialLink>) {
    setLinks(l => l.map(x => x.id === id ? { ...x, ...patch } : x))
  }
  function removeLink(id: string) {
    setLinks(l => l.filter(x => x.id !== id))
  }
  function moveLink(id: string, dir: 'up' | 'down') {
    const idx = links.findIndex(l => l.id === id)
    const swap = dir === 'up' ? idx - 1 : idx + 1
    if (swap < 0 || swap >= links.length) return
    const next = [...links];
    [next[idx], next[swap]] = [next[swap], next[idx]]
    setLinks(next)
  }

  if (isLoading) return <div className="p-8 text-muted">{t('admin.common.loading')}</div>

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.website')}</h1>

      {/* Branding */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.logoTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.logoDesc')}
        </p>

        <div className="flex flex-col gap-5">
          {/* Seitenname */}
          <div>
            <p className="text-sm font-semibold text-content mb-2">{t('admin.settings.siteName')}</p>
            <p className="text-[0.8rem] text-muted mb-2">{t('admin.settings.siteNameDesc')}</p>
            <input
              value={siteName}
              onChange={e => setSiteName(e.target.value)}
              placeholder={t('admin.settings.siteNamePlaceholder')}
              className="px-3 py-2 bg-surface border border-border rounded text-sm w-full max-w-sm"
            />
          </div>
          {/* Navbar Logo */}
          <div>
            <p className="text-sm font-semibold text-content mb-2">{t('admin.settings.navbar')}</p>
            <div className="flex gap-3 items-center flex-wrap">
              {navbarLogoUrl
                ? <img src={navbarLogoUrl} alt={t('admin.settings.navbarLogoAlt')} style={{ maxHeight: 40, maxWidth: 200, background: 'var(--ac-222222,#222222)', borderRadius: 4, padding: 4, objectFit: 'contain' }} />
                : <span className="text-muted text-sm">{t('admin.settings.noLogoSet')}</span>
              }
              <button onClick={() => setShowNavPicker(true)} className={btnCls}>
                {navbarLogoUrl ? t('admin.settings.change') : t('admin.settings.choose')}
              </button>
              {navbarLogoUrl && (
                <button onClick={() => setNavbarLogoUrl('')} style={{ background: 'transparent', border: '1px solid var(--ac-5a1010,#5a1010)', borderRadius: 5, color: 'var(--acf-ff6666,#ff6666)', cursor: 'pointer', fontSize: '0.8rem', padding: '0.3rem 0.7rem' }}>
                  {t('admin.settings.remove')}
                </button>
              )}
            </div>
          </div>

          {/* Footer Logo */}
          <div>
            <p className="text-sm font-semibold text-content mb-2">{t('admin.settings.footer')}</p>
            <div className="flex gap-3 items-center flex-wrap">
              {footerLogoUrl
                ? <img src={footerLogoUrl} alt={t('admin.settings.footerLogoAlt')} style={{ maxWidth: 120, maxHeight: 80, background: 'var(--ac-222222,#222222)', borderRadius: 4, padding: 4, objectFit: 'contain' }} />
                : <span className="text-muted text-sm">{t('admin.settings.noLogoSet')}</span>
              }
              <button onClick={() => setShowFooterPicker(true)} className={btnCls}>
                {footerLogoUrl ? t('admin.settings.change') : t('admin.settings.choose')}
              </button>
              {footerLogoUrl && (
                <button onClick={() => setFooterLogoUrl('')} style={{ background: 'transparent', border: '1px solid var(--ac-5a1010,#5a1010)', borderRadius: 5, color: 'var(--acf-ff6666,#ff6666)', cursor: 'pointer', fontSize: '0.8rem', padding: '0.3rem 0.7rem' }}>
                  {t('admin.settings.remove')}
                </button>
              )}
            </div>
          </div>

          {/* Favicon */}
          <div>
            <p className="text-sm font-semibold text-content mb-2">{t('admin.settings.favicon')}</p>
            <p className="text-[0.8rem] text-muted mb-2">{t('admin.settings.faviconDesc')}</p>
            <div className="flex gap-3 items-center flex-wrap">
              {faviconUrl
                ? <img src={faviconUrl} alt={t('admin.settings.faviconAlt')} style={{ width: 32, height: 32, background: 'var(--ac-222222,#222222)', borderRadius: 4, padding: 4, objectFit: 'contain' }} />
                : <span className="text-muted text-sm">{t('admin.settings.noLogoSet')}</span>
              }
              <input
                ref={faviconFileRef}
                type="file"
                accept=".ico,.png,.gif,.webp,.jpg,.jpeg,image/png,image/x-icon,image/vnd.microsoft.icon,image/gif,image/webp,image/jpeg"
                style={{ display: 'none' }}
                onChange={handleFaviconUpload}
              />
              <button onClick={() => faviconFileRef.current?.click()} className={btnCls} disabled={faviconUploading}>
                {faviconUploading ? t('admin.settings.saving') : t('admin.settings.faviconUpload')}
              </button>
              <button onClick={() => setShowFaviconPicker(true)} className={btnCls}>
                {t('admin.settings.faviconFromLibrary')}
              </button>
              {faviconUrl && (
                <button onClick={() => setFaviconUrl('')} style={{ background: 'transparent', border: '1px solid var(--ac-5a1010,#5a1010)', borderRadius: 5, color: 'var(--acf-ff6666,#ff6666)', cursor: 'pointer', fontSize: '0.8rem', padding: '0.3rem 0.7rem' }}>
                  {t('admin.settings.remove')}
                </button>
              )}
            </div>
            {faviconUploadError && <p className="text-[0.8rem] text-[color:var(--acf-ff6666,#ff6666)] mt-2">{faviconUploadError}</p>}
          </div>
        </div>

        <div className="flex gap-3 items-center mt-5 flex-wrap">
          <button onClick={() => saveBrandingMutation.mutate()} className={btnCls} disabled={saveBrandingMutation.isPending}>
            {saveBrandingMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveBrandingMutation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
        </div>

        {showNavPicker && (
          <MediaPickerModal
            filter="image"
            onSelect={(url) => { setNavbarLogoUrl(url); setShowNavPicker(false) }}
            onClose={() => setShowNavPicker(false)}
          />
        )}
        {showFooterPicker && (
          <MediaPickerModal
            filter="image"
            onSelect={(url) => { setFooterLogoUrl(url); setShowFooterPicker(false) }}
            onClose={() => setShowFooterPicker(false)}
          />
        )}
        {showFaviconPicker && (
          <MediaPickerModal
            filter="image"
            onSelect={(url) => { setFaviconUrl(url); setShowFaviconPicker(false) }}
            onClose={() => setShowFaviconPicker(false)}
          />
        )}
      </section>

      {/* Website-URL */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.siteUrlTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.siteUrlDesc')}
        </p>
        <div className="flex gap-3 items-center flex-wrap">
          <input
            value={siteUrl}
            onChange={e => setSiteUrl(e.target.value)}
            placeholder="http://192.168.1.100:8090"
            className={`${inpCls} w-[300px]`}
          />
          <button onClick={() => saveSiteUrlMutation.mutate()} className={btnCls} disabled={saveSiteUrlMutation.isPending}>
            {saveSiteUrlMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveSiteUrlMutation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
        </div>
        {siteUrl && (
          <div className="mt-5 p-4 bg-bg rounded border border-border">
            <p className="text-xs text-muted mb-2">{t('admin.settings.bookingLinkPreviewLabel')}</p>
            <code className="text-xs text-[color:var(--acf-aaaaaa,#aaaaaa)] break-all">
              {t('admin.settings.bookingLinkSample', { siteUrl })}
            </code>
            <div className="mt-3">
              <a
                href="/meine-buchung?preview=1"
                target="_blank"
                rel="noopener noreferrer"
                className="inline-block px-[0.9rem] py-[0.4rem] bg-[color:var(--ac-333333,#333333)] border border-[color:var(--ac-555555,#555555)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-[0.85rem]">
                {t('admin.settings.bookingPagePreview')}
              </a>
            </div>
          </div>
        )}
      </section>

      {/* Social Media */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.socialTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.socialDesc')}
        </p>

        {links.length === 0 && (
          <p className="text-muted text-sm mb-4">{t('admin.settings.noLinksYet')}</p>
        )}

        <div className="flex flex-col gap-[0.6rem] mb-4">
          {links.map((link, idx) => (
            <div key={link.id} className="flex flex-col gap-[0.4rem] p-3 bg-bg rounded border border-border">
              {/* Handy: Pfeile, Plattform und Entfernen oben, URL und Beschriftung darunter */}
              <div className="flex gap-[0.4rem] items-center max-md:flex-wrap">
                <div className="flex flex-col gap-[2px] mr-[2px]">
                  <button onClick={() => moveLink(link.id, 'up')} disabled={idx === 0}
                    className={`px-[0.3rem] max-md:px-2 max-md:text-[0.8rem] bg-surface2 border border-border rounded text-[0.65rem] ${idx === 0 ? 'text-[color:var(--acf-bbbbbb,#bbbbbb)] cursor-default' : 'text-muted cursor-pointer'}`}>▲</button>
                  <button onClick={() => moveLink(link.id, 'down')} disabled={idx === links.length - 1}
                    className={`px-[0.3rem] max-md:px-2 max-md:text-[0.8rem] bg-surface2 border border-border rounded text-[0.65rem] ${idx === links.length - 1 ? 'text-[color:var(--acf-bbbbbb,#bbbbbb)] cursor-default' : 'text-muted cursor-pointer'}`}>▼</button>
                </div>
                <select value={link.platform} className={`${inpCls} w-[130px] max-md:w-auto max-md:flex-1 max-md:min-w-0`}
                  onChange={e => updateLink(link.id, { platform: e.target.value as SocialPlatform })}>
                  {PLATFORM_KEYS.map(v => <option key={v} value={v}>{t(`admin.settings.platforms.${v}`)}</option>)}
                </select>
                <input placeholder={t(link.platform === 'email' ? 'admin.blockEditor.emailPlaceholder' : 'admin.settings.urlPlaceholder')} value={link.url} className={`${inpCls} flex-1 max-md:order-4 max-md:flex-none max-md:w-full`}
                  onChange={e => updateLink(link.id, { url: e.target.value })} />
                <input placeholder={t('admin.settings.labelPlaceholder')} value={link.label ?? ''} className={`${inpCls} w-[140px] max-md:order-5 max-md:w-full`}
                  onChange={e => updateLink(link.id, { label: e.target.value })} />
                <button onClick={() => removeLink(link.id)}
                  className="px-[0.6rem] py-[0.35rem] max-md:min-h-10 max-md:min-w-10 max-md:order-3 bg-transparent border border-[color:var(--ac-5a1010,#5a1010)] rounded text-[color:var(--acf-ff6666,#ff6666)] cursor-pointer">
                  ×
                </button>
              </div>
              {link.platform === 'custom' && (
                <input placeholder={t('admin.settings.logoUrlPlaceholder')} value={link.logoUrl ?? ''} className={inpCls}
                  onChange={e => updateLink(link.id, { logoUrl: e.target.value })} />
              )}
            </div>
          ))}
        </div>

        <div className="flex gap-3 items-center flex-wrap">
          <button onClick={addLink} className="px-5 py-2 bg-surface2 border border-border text-content rounded text-sm font-semibold cursor-pointer">+ {t('admin.settings.addLink')}</button>
          <button onClick={() => saveMutation.mutate()} className={btnCls} disabled={saveMutation.isPending}>
            {saveMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveMutation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
        </div>

        {links.length > 0 && (
          <div className="mt-6 pt-5 border-t border-border">
            <p className="text-xs text-muted mb-[0.6rem]">{t('admin.settings.preview')}</p>
            <SocialLinksBar links={links} />
          </div>
        )}
      </section>

      {/* Google Analytics */}
      <section className="bg-surface rounded-lg p-6 border border-border">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.analyticsTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.analyticsDesc', { example: 'G-XXXXXXXXXX' })}
        </p>
        <div className="flex gap-3 items-center max-md:flex-wrap">
          <input
            value={gaId}
            onChange={e => setGaId(e.target.value)}
            placeholder="G-XXXXXXXXXX"
            className={`${inpCls} w-[220px] max-md:w-auto max-md:flex-1 max-md:min-w-0`}
          />
          <button onClick={() => saveAnalyticsMutation.mutate()} className={btnCls} disabled={saveAnalyticsMutation.isPending}>
            {saveAnalyticsMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveAnalyticsMutation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.settings.saved')}</span>}
        </div>
        {gaId && (
          <p className="text-xs text-muted mt-3">
            {t('admin.settings.analyticsActive')} <strong className="text-content">{gaId}</strong>
          </p>
        )}
      </section>
    </div>
  )
}
