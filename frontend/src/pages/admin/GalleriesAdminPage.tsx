import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { GalleryAdminItem } from '../../types'
import RichTextEditor from '../../components/RichTextEditor'
import { Translatable } from '../../components/admin/LocalizedField'
import { useIsMobile } from '../../hooks/useIsMobile'

// Übersetzungsfeld im Aussehen von S.input (Translatable nimmt nur Klassen)
const translationInputCls = 'w-full box-border bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-333333,#333333)] rounded-[5px] px-3 py-2 text-[color:var(--acf-e8e4dc,#e8e4dc)] text-sm font-inherit'

interface UpsertForm {
  id?: string
  slug: string
  title: string
  description: string
  r2Bucket: string
  r2Prefix: string
  sortOrder: number
  isPublished: boolean
}

const emptyForm = (): UpsertForm => ({
  slug: '', title: '', description: '', r2Bucket: '', r2Prefix: '',
  sortOrder: 0, isPublished: false,
})

const S: Record<string, React.CSSProperties> = {
  page: { maxWidth: 1100, margin: '0 auto', width: '100%', padding: '32px 24px' },
  header: { display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: 32 },
  h1: { margin: 0, fontSize: '1.6rem', fontWeight: 700, color: 'var(--acf-e8e4dc,#e8e4dc)' },
  btnPrimary: { padding: '8px 18px', background: '#c8282d', color: '#fff', border: 'none', borderRadius: 6, cursor: 'pointer', fontWeight: 600, fontSize: 14 },
  card: { background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-2e2e2e,#2e2e2e)', borderRadius: 8, padding: '16px 20px', display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', gap: 16 },
  cardTitle: { fontWeight: 600, color: 'var(--acf-e8e4dc,#e8e4dc)', marginBottom: 2 },
  cardSub: { color: 'var(--acf-888888,#888888)', fontSize: 13 },
  badgeOn: { display: 'inline-block', marginLeft: 8, fontSize: 11, padding: '2px 8px', borderRadius: 20, background: 'rgba(40,180,80,0.15)', color: 'var(--acf-4caf50,#4caf50)', border: '1px solid var(--ac-2e7d32,#2e7d32)' } as React.CSSProperties,
  badgeOff: { display: 'inline-block', marginLeft: 8, fontSize: 11, padding: '2px 8px', borderRadius: 20, background: 'var(--ac-222222,#222222)', color: 'var(--acf-666666,#666666)', border: '1px solid var(--ac-333333,#333333)' } as React.CSSProperties,
  actions: { display: 'flex', gap: 8, flexShrink: 0 },
  btnSecondary: { padding: '5px 12px', background: 'transparent', color: 'var(--acf-cccccc,#cccccc)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 5, cursor: 'pointer', fontSize: 13 },
  btnDanger: { padding: '5px 12px', background: 'transparent', color: 'var(--acf-cc6666,#cc6666)', border: '1px solid var(--ac-443333,#443333)', borderRadius: 5, cursor: 'pointer', fontSize: 13 },
  scanOk: { marginTop: 10, fontSize: 13, color: 'var(--acf-4caf50,#4caf50)' },
  overlay: { position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)', zIndex: 50, display: 'flex', alignItems: 'center', justifyContent: 'center' },
  modal: { background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2e2e2e,#2e2e2e)', borderRadius: 12, padding: 32, width: '100%', maxWidth: 480, maxHeight: '85vh', overflowY: 'auto' as const },
  modalTitle: { margin: '0 0 24px', fontSize: '1.2rem', fontWeight: 700, color: 'var(--acf-e8e4dc,#e8e4dc)' },
  label: { display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 16 },
  labelText: { fontSize: 13, color: 'var(--acf-888888,#888888)' },
  input: { background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 5, padding: '8px 12px', color: 'var(--acf-e8e4dc,#e8e4dc)', fontSize: 14, fontFamily: 'inherit' },
  textarea: { background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 5, padding: '8px 12px', color: 'var(--acf-e8e4dc,#e8e4dc)', fontSize: 14, fontFamily: 'inherit', resize: 'vertical' as const },
  checkRow: { display: 'flex', alignItems: 'center', gap: 10, marginBottom: 16, cursor: 'pointer' },
  checkLabel: { fontSize: 14, color: 'var(--acf-cccccc,#cccccc)' },
  modalActions: { display: 'flex', gap: 10, marginTop: 24 },
}

// Handy: schmalerer Rand, Seitenkopf und Karten umbrechend, Aktionen in eigener Zeile, größere Tippflächen
const M: Record<string, React.CSSProperties> = {
  page: { padding: 16 },
  header: { flexWrap: 'wrap', gap: 12, marginBottom: 24 },
  card: { flexWrap: 'wrap', padding: 14, gap: 12 },
  actions: { flexBasis: '100%', flexWrap: 'wrap', flexShrink: 1 },
  btn: { minHeight: 36, padding: '6px 12px' },
  overlay: { padding: 16 },
  modal: { padding: 20, maxHeight: '90dvh' },
}

function HelpBox() {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const box: React.CSSProperties = { background: 'var(--ac-111a22,#111a22)', border: '1px solid var(--ac-1e3a55,#1e3a55)', borderRadius: 8, marginBottom: 24 }
  const toggle: React.CSSProperties = { width: '100%', textAlign: 'left', background: 'none', border: 'none', color: 'var(--acf-6aa3cc,#6aa3cc)', cursor: 'pointer', padding: '10px 16px', fontSize: 13, fontWeight: 600, display: 'flex', alignItems: 'center', gap: 8 }
  const body: React.CSSProperties = { padding: '0 16px 16px', display: 'flex', flexDirection: 'column', gap: 20 }
  const section: React.CSSProperties = { borderLeft: '2px solid var(--ac-1e3a55,#1e3a55)', paddingLeft: 12 }
  const h: React.CSSProperties = { margin: '0 0 4px', fontSize: 13, fontWeight: 700, color: 'var(--acf-88bbdd,#88bbdd)' }
  const p: React.CSSProperties = { margin: 0, fontSize: 12.5, color: 'var(--acf-8a9aaa,#8a9aaa)', lineHeight: 1.6 }
  const code: React.CSSProperties = { fontFamily: 'monospace', background: 'var(--ac-0d1a24,#0d1a24)', border: '1px solid var(--ac-1e3a55,#1e3a55)', borderRadius: 3, padding: '0 4px', fontSize: 11.5, color: 'var(--acf-aaccee,#aaccee)' }

  return (
    <div style={box}>
      <button style={toggle} onClick={() => setOpen(o => !o)}>
        <span>{open ? '▾' : '▸'}</span> {t('admin.galleries.help.toggle')}
      </button>
      {open && (
        <div style={body}>

          <div style={section}>
            <p style={h}>{t('admin.galleries.help.scanTitle')}</p>
            <p style={p}>
              {t('admin.galleries.help.scanBody')}
            </p>
          </div>

          <div style={section}>
            <p style={h}>{t('admin.galleries.help.thumbsTitle')}</p>
            <p style={p}>
              {t('admin.galleries.help.thumbsBody')}
              {' '}<span style={code}>{'{prefix}/thumbs/{dateiname}.jpg'}</span>
            </p>
          </div>

          <div style={section}>
            <p style={h}>{t('admin.galleries.help.cacheTitle')}</p>
            <p style={p}>
              {t('admin.galleries.help.cacheBody')}
              {' '}<span style={code}>Cache-Control: public, max-age=31536000, immutable</span>
            </p>
          </div>

          <div style={{ ...section, borderColor: 'var(--ac-2a3a1a,#2a3a1a)' }}>
            <p style={{ ...h, color: 'var(--acf-99cc77,#99cc77)' }}>{t('admin.galleries.help.setupTitle')}</p>
            <p style={p}>
              <strong style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{t('admin.galleries.help.step1')}</strong>{' '}
              {t('admin.galleries.help.step1Body')}{' '}<span style={code}>larp-art-bilder</span>{' '}{t('admin.galleries.help.step1Suffix')}<br /><br />
              <strong style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{t('admin.galleries.help.step2')}</strong>{' '}
              {t('admin.galleries.help.step2Body')}{' '}<span style={code}>bilder.larp-art.eu</span>{' '}{t('admin.galleries.help.step2Suffix')}{' '}<span style={code}>Cloudflare:R2PublicBaseUrl</span>{' '}{t('admin.galleries.help.step2Suffix2')}<br /><br />
              <strong style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{t('admin.galleries.help.step3')}</strong>{' '}
              {t('admin.galleries.help.step3Body')}{' '}<span style={code}>Cloudflare:R2AccessKey</span>{t('admin.galleries.help.step3Suffix')}{' '}<span style={code}>Cloudflare:R2SecretKey</span><br /><br />
              <strong style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{t('admin.galleries.help.step4')}</strong>{' '}
              {t('admin.galleries.help.step4Body')}{' '}<span style={code}>Cloudflare:AccountId</span>{' '}{t('admin.galleries.help.step4Suffix')}<br /><br />
              <strong style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{t('admin.galleries.help.step5')}</strong>{' '}
              {t('admin.galleries.help.step5Body')}{' '}<span style={code}>wintergrafie/</span>{t('admin.galleries.help.step5Suffix')}
            </p>
          </div>

        </div>
      )}
    </div>
  )
}

export default function GalleriesAdminPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [form, setForm] = useState<UpsertForm | null>(null)
  const [scanning, setScanning] = useState<string | null>(null)
  const [thumbing, setThumbing] = useState<string | null>(null)
  const [fixingCache, setFixingCache] = useState<string | null>(null)
  const [thumbProgress, setThumbProgress] = useState<{ done: number; total: number } | null>(null)
  const [scanResult, setScanResult] = useState<{ id: string; added: number; total: number } | null>(null)
  const isMobile = useIsMobile()
  // Stil plus Handy-Ergänzung
  const st = (base: React.CSSProperties, mobile?: React.CSSProperties): React.CSSProperties => isMobile && mobile ? { ...base, ...mobile } : base

  const { data: galleries, isLoading } = useQuery({
    queryKey: ['galleries-admin'],
    queryFn: () => apiClient.get<GalleryAdminItem[]>('/galleries/admin').then(r => r.data),
  })

  const save = useMutation({
    mutationFn: (f: UpsertForm) =>
      f.id ? apiClient.put(`/galleries/admin/${f.id}`, toPayload(f))
            : apiClient.post('/galleries/admin', toPayload(f)),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['galleries-admin'] }); setForm(null) },
  })

  const reorder = async (list: GalleryAdminItem[], fromIdx: number, toIdx: number) => {
    const reordered = [...list]
    const [moved] = reordered.splice(fromIdx, 1)
    reordered.splice(toIdx, 0, moved)
    await apiClient.put('/galleries/admin/reorder', reordered.map(g => g.id))
    qc.invalidateQueries({ queryKey: ['galleries-admin'] })
  }

  const del = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/galleries/admin/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['galleries-admin'] }),
  })

  const scan = async (id: string) => {
    setScanning(id)
    setScanResult(null)
    try {
      const res = await apiClient.post<{ added: number; total: number }>(`/galleries/admin/${id}/scan`)
      setScanResult({ id, ...res.data })
      qc.invalidateQueries({ queryKey: ['galleries-admin'] })
    } catch (e: unknown) {
      const data = (e as { response?: { data?: unknown } })?.response?.data
      const msg = data && typeof data === 'object' && 'detail' in data
        ? String((data as { detail: unknown }).detail)
        : typeof data === 'string' ? data : JSON.stringify(data) ?? t('admin.galleries.unknownError')
      alert(t('admin.galleries.scanErrorPrefix') + msg)
    } finally {
      setScanning(null)
    }
  }

  const generateThumbs = async (id: string, imageCount: number) => {
    setThumbing(id)
    setThumbProgress({ done: 0, total: imageCount })
    let totalDone = 0
    let total = 0
    let errorStreak = 0
    try {
      while (true) {
        try {
          const res = await apiClient.post<{ done: number; failed: number; remaining: number }>(
            `/galleries/admin/${id}/thumbs`,
            null,
            { timeout: 300_000 }
          )
          const { done, failed, remaining } = res.data
          totalDone += done
          if (total === 0) total = done + failed + remaining
          errorStreak = 0
          setThumbProgress({ done: totalDone, total })
          if (remaining === 0) break
          if (done === 0 && failed > 0) throw new Error(t('admin.galleries.thumbsAllFailed', { count: failed }))
        } catch {
          errorStreak++
          if (errorStreak >= 3) throw new Error(t('admin.galleries.tooManyErrors'))
          // Bei Timeout: kurz warten, dann automatisch weitermachen
          await new Promise(r => setTimeout(r, 1000))
        }
      }
      alert(t('admin.galleries.thumbsDone', { done: totalDone, total }))
      qc.invalidateQueries({ queryKey: ['galleries-admin'] })
    } catch (e) {
      alert(t('admin.galleries.thumbsAborted', { done: totalDone }))
    } finally {
      setThumbing(null)
      setThumbProgress(null)
    }
  }

  const fixCache = async (id: string, imageCount: number) => {
    if (!confirm(t('admin.galleries.cacheConfirm', { count: imageCount }))) return
    setFixingCache(id)
    try {
      const res = await apiClient.post<{ done: number; failed: number }>(`/galleries/admin/${id}/fix-cache`, null, { timeout: 300_000 })
      alert(t('admin.galleries.cacheDone', {
        done: res.data.done,
        failedSuffix: res.data.failed ? t('admin.galleries.cacheFailedSuffix', { count: res.data.failed }) : '',
      }))
    } catch {
      alert(t('admin.galleries.cacheAborted'))
    } finally {
      setFixingCache(null)
    }
  }

  const toPayload = (f: UpsertForm) => ({
    slug: f.slug, title: f.title, description: f.description || null,
    r2Bucket: f.r2Bucket, r2Prefix: f.r2Prefix,
    sortOrder: Number(f.sortOrder), isPublished: f.isPublished,
  })

  const set = (k: keyof UpsertForm, v: unknown) => setForm(f => f ? { ...f, [k]: v } : f)

  if (isLoading) return <div style={{ padding: 32, color: 'var(--acf-888888,#888888)' }}>{t('admin.galleries.loading')}</div>

  return (
    <div style={st(S.page, M.page)}>
      <div style={st(S.header, M.header)}>
        <h1 style={S.h1}>{t('admin.galleries.title')}</h1>
        <button style={S.btnPrimary} onClick={() => setForm(emptyForm())}>+ {t('admin.galleries.newGallery')}</button>
      </div>

      <HelpBox />

      {(!galleries || galleries.length === 0) && (
        <p style={{ color: 'var(--acf-666666,#666666)' }}>{t('admin.galleries.empty')}</p>
      )}

      <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
        {galleries?.map((g, idx) => (
          <div key={g.id} style={st(S.card, M.card)}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flexShrink: 0 }}>
              <button style={st(S.btnSecondary, M.btn)} disabled={idx === 0} onClick={() => reorder(galleries, idx, idx - 1)}>▲</button>
              <button style={st(S.btnSecondary, M.btn)} disabled={idx === galleries.length - 1} onClick={() => reorder(galleries, idx, idx + 1)}>▼</button>
            </div>

            <div style={{ minWidth: 0, flex: 1 }}>
              <div>
                <span style={S.cardTitle}>{g.title}</span>
                <span style={g.isPublished ? S.badgeOn : S.badgeOff}>{g.isPublished ? t('admin.galleries.published') : t('admin.galleries.draft')}</span>
              </div>
              <div style={S.cardSub}>{g.r2Bucket}/{g.r2Prefix} · {t('admin.galleries.imageCount', { count: g.imageCount })}</div>
              {scanResult?.id === g.id && (
                <div style={S.scanOk}>{t('admin.galleries.scanResult', { added: scanResult.added, total: scanResult.total })}</div>
              )}
            </div>

            <div style={st(S.actions, M.actions)}>
              <button style={st(S.btnSecondary, M.btn)} onClick={() => scan(g.id)} disabled={scanning === g.id || thumbing === g.id || fixingCache === g.id}>
                {scanning === g.id ? t('admin.galleries.scanning') : t('admin.galleries.scan')}
              </button>
              <button style={{ ...st(S.btnSecondary, M.btn), minWidth: 110 }} onClick={() => generateThumbs(g.id, g.imageCount)} disabled={scanning === g.id || thumbing === g.id || fixingCache === g.id}>
                {thumbing === g.id
                  ? (thumbProgress ? t('admin.galleries.thumbing', { done: thumbProgress.done, total: thumbProgress.total }) : t('admin.galleries.thumbingShort'))
                  : t('admin.galleries.thumbs')}
              </button>
              <button style={st(S.btnSecondary, M.btn)} onClick={() => fixCache(g.id, g.imageCount)} disabled={scanning === g.id || thumbing === g.id || fixingCache === g.id}>
                {fixingCache === g.id ? t('admin.galleries.fixingCache') : t('admin.galleries.cache')}
              </button>
              <button style={st(S.btnSecondary, M.btn)} onClick={() => setForm({
                id: g.id, slug: g.slug, title: g.title, description: g.description ?? '',
                r2Bucket: g.r2Bucket, r2Prefix: g.r2Prefix, sortOrder: g.sortOrder, isPublished: g.isPublished,
              })}>{t('admin.galleries.edit')}</button>
              <button style={st(S.btnDanger, M.btn)} onClick={() => { if (confirm(t('admin.galleries.deleteConfirm'))) del.mutate(g.id) }}>{t('admin.galleries.delete')}</button>
            </div>
          </div>
        ))}
      </div>

      {form && (
        <div style={st(S.overlay, M.overlay)}>
          <div style={st(S.modal, M.modal)}>
            <h2 style={S.modalTitle}>{form.id ? t('admin.galleries.editTitle') : t('admin.galleries.newTitle')}</h2>

            {([
              ['title', t('admin.galleries.fieldTitle')],
              ['slug', t('admin.galleries.fieldSlug')],
              ['r2Bucket', t('admin.galleries.fieldBucket')],
              ['r2Prefix', t('admin.galleries.fieldPrefix')],
            ] as const).map(([key, label]) => (
              <label key={key} style={S.label}>
                <span style={S.labelText}>{label}</span>
                {key === 'title' ? (
                  <Translatable source={form.title} inputClassName={translationInputCls}>
                    <input value={form.title} onChange={e => set('title', e.target.value)} style={{ ...S.input, width: '100%', boxSizing: 'border-box' }} />
                  </Translatable>
                ) : (
                  <input value={(form as never)[key]} onChange={e => set(key, e.target.value)} style={S.input} />
                )}
              </label>
            ))}

            <div style={{ marginBottom: 16 }}>
              <div style={S.labelText}>{t('admin.galleries.fieldDescription')}</div>
              <Translatable source={form.description} multiline inputClassName={`${translationInputCls} min-h-[120px] resize-y`}>
                <div style={{ marginTop: 4 }}>
                  <RichTextEditor value={form.description} onChange={v => set('description', v)} minHeight={120} />
                </div>
              </Translatable>
            </div>

            <label style={S.label}>
              <span style={S.labelText}>{t('admin.galleries.fieldSortOrder')}</span>
              <input type="number" value={form.sortOrder} onChange={e => set('sortOrder', e.target.value)} style={{ ...S.input, width: 80 }} />
            </label>

            <label style={S.checkRow}>
              <input type="checkbox" checked={form.isPublished} onChange={e => set('isPublished', e.target.checked)} />
              <span style={S.checkLabel}>{t('admin.galleries.fieldPublished')}</span>
            </label>

            <div style={S.modalActions}>
              <button style={{ ...S.btnPrimary, flex: 1 }} onClick={() => save.mutate(form)} disabled={save.isPending}>
                {save.isPending ? t('admin.galleries.saving') : t('admin.galleries.save')}
              </button>
              <button style={{ ...S.btnSecondary, flex: 1 }} onClick={() => setForm(null)}>{t('admin.galleries.cancel')}</button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
