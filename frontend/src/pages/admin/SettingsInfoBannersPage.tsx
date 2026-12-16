import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  infoBannersApi, INFO_BANNER_POSITIONS, INFO_BANNER_STYLES, type InfoBanner,
} from '../../api/infoBanners'
import { InfoBannerBox } from '../../components/InfoBanners'
import { useDialogs } from '../../components/ui/DialogProvider'
import { btnCls, inpCls } from './settingsShared'

const feld = `${inpCls} w-full min-w-0`
const leiseCls = 'px-3 py-1.5 bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-40 disabled:cursor-default'

/** ISO-Zeitpunkt → Wert für datetime-local (Ortszeit des Browsers). */
function toLocalInput(iso?: string | null): string {
  if (!iso) return ''
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return ''
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`
}

/** datetime-local (Ortszeit) → ISO mit Zeitzone; leer → null. */
function fromLocalInput(value: string): string | null {
  if (!value) return null
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? null : d.toISOString()
}

type Status = 'visible' | 'planned' | 'expired' | 'off' | 'incomplete'

function statusOf(b: InfoBanner, now: number): Status {
  if (!b.isActive) return 'off'
  if (b.permanent) return 'visible'
  if (!b.startsAt || !b.endsAt) return 'incomplete'
  if (now < new Date(b.startsAt).getTime()) return 'planned'
  if (now >= new Date(b.endsAt).getTime()) return 'expired'
  return 'visible'
}

const STATUS_COLOR: Record<Status, string> = {
  visible: '#15803d', planned: '#1d5f9e', expired: '#888888', off: '#888888', incomplete: '#b45309',
}

// crypto.randomUUID gibt es nur über https oder localhost; die Verwaltung läuft mitunter über http im eigenen Netz
function uuid(): string {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
    const r = Math.random() * 16 | 0
    return (c === 'x' ? r : (r & 0x3 | 0x8)).toString(16)
  })
}

function newBanner(): InfoBanner {
  return {
    id: uuid(), isActive: true, title: '', text: '', linkUrl: '', linkLabel: '',
    position: 'aboveFooter', style: 'info', permanent: true, startsAt: null, endsAt: null, fullWidth: false,
  }
}

/** Einstellungen → Infobanner: Liste anlegen, ordnen, je Banner Position, Stil und Sichtbarkeit (dauerhaft oder Zeitraum). */
export default function SettingsInfoBannersPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { confirm } = useDialogs()
  const { data, isLoading } = useQuery({ queryKey: ['info-banners-admin'], queryFn: infoBannersApi.all })
  const [list, setList] = useState<InfoBanner[]>([])
  const [dirty, setDirty] = useState(false)
  const now = Date.now()

  useEffect(() => { if (data) { setList(data); setDirty(false) } }, [data])

  const save = useMutation({
    mutationFn: () => infoBannersApi.save(list),
    onSuccess: saved => {
      qc.setQueryData(['info-banners-admin'], saved)
      qc.invalidateQueries({ queryKey: ['info-banners'] })
      setList(saved)
      setDirty(false)
    },
  })

  const change = (next: InfoBanner[]) => { setList(next); setDirty(true); save.reset() }
  const update = (id: string, patch: Partial<InfoBanner>) => change(list.map(b => b.id === id ? { ...b, ...patch } : b))
  const move = (i: number, dir: -1 | 1) => {
    const j = i + dir
    if (j < 0 || j >= list.length) return
    const next = [...list];
    [next[i], next[j]] = [next[j], next[i]]
    change(next)
  }

  const errorText = (save.error as { response?: { data?: { error?: string } } } | null)?.response?.data?.error

  if (isLoading) return <div className="p-8 text-muted">{t('admin.common.loading')}</div>

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-2">{t('admin.infoBanners.title')}</h1>
      <p className="text-[0.85rem] text-muted mb-6 max-w-[70ch]">{t('admin.infoBanners.intro')}</p>

      {list.length === 0 && <p className="text-sm text-muted mb-4">{t('admin.infoBanners.empty')}</p>}

      <div className="grid gap-4 mb-6">
        {list.map((b, i) => {
          const status = statusOf(b, now)
          const name = b.title || t('admin.infoBanners.number', { n: i + 1 })
          return (
            <section key={b.id} className="bg-surface rounded-lg p-4 sm:p-6 border border-border min-w-0" data-testid="infobanner-eintrag">
              <div className="flex items-center gap-3 flex-wrap mb-4">
                <h2 className="text-[1rem] text-content font-semibold m-0 grow min-w-0 [overflow-wrap:anywhere]">{name}</h2>
                <span className="text-xs font-semibold" style={{ color: STATUS_COLOR[status] }} data-testid="infobanner-status">
                  ● {t(`admin.infoBanners.status.${status}`)}
                </span>
                <button type="button" className={leiseCls} onClick={() => move(i, -1)} disabled={i === 0}
                        aria-label={t('admin.infoBanners.moveUp')} title={t('admin.infoBanners.moveUp')}>↑</button>
                <button type="button" className={leiseCls} onClick={() => move(i, 1)} disabled={i === list.length - 1}
                        aria-label={t('admin.infoBanners.moveDown')} title={t('admin.infoBanners.moveDown')}>↓</button>
                <button type="button" className={leiseCls}
                        onClick={async () => { if (await confirm({ message: t('admin.infoBanners.removeConfirm', { name }), danger: true })) change(list.filter(x => x.id !== b.id)) }}>
                  {t('admin.infoBanners.remove')}
                </button>
              </div>

              <label className="flex items-center gap-2 text-sm text-content mb-4 cursor-pointer">
                <input type="checkbox" checked={b.isActive} onChange={e => update(b.id, { isActive: e.target.checked })} />
                {t('admin.infoBanners.active')}
              </label>

              <div className="grid gap-4 md:grid-cols-2">
                <div className="grid gap-3 min-w-0">
                  <label className="grid gap-1 text-xs text-muted">{t('admin.infoBanners.titleLabel')}
                    <input className={feld} maxLength={120} value={b.title ?? ''} onChange={e => update(b.id, { title: e.target.value })} />
                  </label>
                  <label className="grid gap-1 text-xs text-muted">
                    <span>{t('admin.infoBanners.textLabel')} <span className="float-right">{(b.text ?? '').length}/1000</span></span>
                    <textarea className={feld} rows={4} maxLength={1000} value={b.text ?? ''} onChange={e => update(b.id, { text: e.target.value })} />
                  </label>
                  <div className="grid gap-3 sm:grid-cols-[2fr_1fr]">
                    <label className="grid gap-1 text-xs text-muted min-w-0">{t('admin.infoBanners.linkUrl')}
                      <input className={feld} maxLength={500} inputMode="url" placeholder="https://…" value={b.linkUrl ?? ''}
                             onChange={e => update(b.id, { linkUrl: e.target.value })} />
                    </label>
                    <label className="grid gap-1 text-xs text-muted min-w-0">{t('admin.infoBanners.linkLabel')}
                      <input className={feld} maxLength={60} placeholder={t('admin.infoBanners.linkLabelPlaceholder')} value={b.linkLabel ?? ''}
                             onChange={e => update(b.id, { linkLabel: e.target.value })} />
                    </label>
                  </div>
                </div>

                <div className="grid gap-3 content-start min-w-0">
                  <div className="grid gap-3 sm:grid-cols-2">
                    <label className="grid gap-1 text-xs text-muted min-w-0">{t('admin.infoBanners.position')}
                      <select className={feld} value={b.position} onChange={e => update(b.id, { position: e.target.value as InfoBanner['position'] })}>
                        {INFO_BANNER_POSITIONS.map(p => <option key={p} value={p}>{t(`admin.infoBanners.positions.${p}`)}</option>)}
                      </select>
                    </label>
                    <label className="grid gap-1 text-xs text-muted min-w-0">{t('admin.infoBanners.style')}
                      <select className={feld} value={b.style} onChange={e => update(b.id, { style: e.target.value as InfoBanner['style'] })}>
                        {INFO_BANNER_STYLES.map(s => <option key={s} value={s}>{t(`admin.infoBanners.styles.${s}`)}</option>)}
                      </select>
                    </label>
                  </div>

                  <label className="flex items-center gap-2 text-sm text-content cursor-pointer">
                    <input type="checkbox" checked={!!b.fullWidth} onChange={e => update(b.id, { fullWidth: e.target.checked })} />
                    {t('admin.infoBanners.fullWidth')}
                  </label>

                  <fieldset className="border-0 p-0 m-0 grid gap-2 min-w-0">
                    <legend className="text-xs text-muted mb-1 p-0">{t('admin.infoBanners.visibility')}</legend>
                    <div className="flex gap-4 flex-wrap text-sm text-content">
                      <label className="flex items-center gap-2 cursor-pointer">
                        <input type="radio" name={`sicht-${b.id}`} checked={b.permanent} onChange={() => update(b.id, { permanent: true })} />
                        {t('admin.infoBanners.permanent')}
                      </label>
                      <label className="flex items-center gap-2 cursor-pointer">
                        <input type="radio" name={`sicht-${b.id}`} checked={!b.permanent} onChange={() => update(b.id, { permanent: false })} />
                        {t('admin.infoBanners.period')}
                      </label>
                    </div>
                    {!b.permanent && (
                      <div className="grid gap-3 sm:grid-cols-2">
                        <label className="grid gap-1 text-xs text-muted min-w-0">{t('admin.infoBanners.from')}
                          <input type="datetime-local" className={feld} value={toLocalInput(b.startsAt)}
                                 onChange={e => update(b.id, { startsAt: fromLocalInput(e.target.value) })} />
                        </label>
                        <label className="grid gap-1 text-xs text-muted min-w-0">{t('admin.infoBanners.to')}
                          <input type="datetime-local" className={feld} value={toLocalInput(b.endsAt)} min={toLocalInput(b.startsAt) || undefined}
                                 onChange={e => update(b.id, { endsAt: fromLocalInput(e.target.value) })} />
                        </label>
                      </div>
                    )}
                  </fieldset>

                  <div className="min-w-0">
                    <p className="text-xs text-muted mb-1">{t('admin.infoBanners.preview')}</p>
                    {(b.title?.trim() || b.text?.trim())
                      ? <InfoBannerBox banner={b} preview />
                      : <p className="text-xs text-muted m-0">—</p>}
                  </div>
                </div>
              </div>
            </section>
          )
        })}
      </div>

      <div className="flex gap-3 items-center flex-wrap">
        <button type="button" className={leiseCls} onClick={() => change([...list, newBanner()])}>{t('admin.infoBanners.add')}</button>
        <button type="button" className={btnCls} onClick={() => save.mutate()} disabled={save.isPending || !dirty}
                style={{ opacity: save.isPending || !dirty ? 0.6 : 1 }}>
          {save.isPending ? t('admin.infoBanners.saving') : t('admin.infoBanners.save')}
        </button>
        {dirty && !save.isError && <span className="text-sm text-muted">{t('admin.infoBanners.unsaved')}</span>}
        {save.isSuccess && !dirty && <span className="text-sm font-semibold" style={{ color: '#15803d' }}>✓ {t('admin.infoBanners.saved')}</span>}
        {save.isError && <span role="alert" className="text-sm text-red-500">{errorText || t('admin.infoBanners.saveError')}</span>}
      </div>
    </div>
  )
}
