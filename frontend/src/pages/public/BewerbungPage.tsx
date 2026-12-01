import { useState, useEffect, useCallback, type Dispatch, type SetStateAction } from 'react'
import { useSearchParams, Link } from 'react-router-dom'
import { useEditor, EditorContent } from '@tiptap/react'
import StarterKit from '@tiptap/starter-kit'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { prepareImage, ImagePrepFailure, MAX_IMAGE_BYTES, formatMb } from '../../utils/imageUpload'
import { sanitizeHtml } from '../../utils/sanitizeHtml'

interface Application {
  id: string
  title?: string | null
  status: 'Pending' | 'Accepted' | 'Rejected' | string
  reviewNote?: string | null
  createdAt: string
  characterType?: string | null
  description: string
  image1Url?: string | null
  image2Url?: string | null
  image3Url?: string | null
}

interface BookingInfo {
  firstName: string
  lastName: string
  email: string
  characterType?: string
  category?: { name: string }
  applications?: Application[]
  maxApplications?: number
  applicationCharacterTypes?: string[]
}

// Was das Formular gerade tut: eine neue Bewerbung (optional mit einer eigenen als Vorlage) oder eine in Prüfung ändern
type FormMode = { kind: 'new'; template?: Application } | { kind: 'edit'; app: Application }

const imagesOf = (a: Application) => [a.image1Url ?? null, a.image2Url ?? null, a.image3Url ?? null]

export default function BewerbungPage() {
  const { t, i18n } = useTranslation()
  const [params] = useSearchParams()
  const email = params.get('email') ?? ''
  const code = params.get('code') ?? ''

  const [booking, setBooking] = useState<BookingInfo | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [mode, setMode] = useState<FormMode | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [listError, setListError] = useState<string | null>(null)

  const load = useCallback(() => {
    if (!email || !code) return Promise.resolve(null)
    return apiClient.get<BookingInfo>('/ticket-portal/my-booking', { params: { email, code } })
      .then(r => { setBooking(r.data); return r.data })
      .catch(() => { setLoadError(t('public.application.notFound')); return null })
  }, [email, code, t])

  // Ohne eigene Bewerbung gleich das Formular zeigen
  useEffect(() => {
    load().then(b => { if (b && (b.applications ?? []).length === 0) setMode({ kind: 'new' }) })
  }, [load])

  const apps = booking?.applications ?? []
  const accepted = apps.find(a => a.status === 'Accepted')
  const pendingCount = apps.filter(a => a.status === 'Pending').length
  const max = booking?.maxApplications ?? 5
  const canAddMore = !accepted && pendingCount < max

  async function withdraw(app: Application, number: number) {
    if (!window.confirm(t('public.application.withdrawConfirm', { number }))) return
    setListError(null)
    try {
      await apiClient.post(`/character-applications/${app.id}/withdraw`, { email, code })
      setNotice(t('public.application.withdrawn', { number }))
      if (mode?.kind === 'edit' && mode.app.id === app.id) setMode(null)
      await load()
    } catch {
      setListError(t('public.application.withdrawFailed'))
    }
  }

  async function onSaved(wasEdit: boolean) {
    setMode(null)
    setNotice(wasEdit ? t('public.application.savedNotice') : t('public.application.submittedNotice'))
    await load()
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  return (
    <div className="max-w-[720px] mx-auto px-6 py-12 pb-16">
      <Link to="/" className="text-muted text-sm">← {t('public.application.backToHome')}</Link>
      <h1 className="font-heading text-[clamp(1.6rem,4vw,2.2rem)] mt-3 mb-1">{t('public.application.title')}</h1>
      <p className="text-muted mb-8 text-sm">{t('public.application.subtitleMulti', { max })}</p>

      {!email || !code ? (
        <div className="p-4 bg-[#1a1400] border border-[#554400] rounded text-[#cc9] text-sm">{t('public.application.useLinkHint')}</div>
      ) : loadError ? (
        <div className="p-4 bg-[#1a0000] border border-[#550000] rounded text-[#f88] text-sm">{loadError}</div>
      ) : !booking ? (
        <p className="text-muted text-sm">{t('public.loading')}</p>
      ) : (
        <div className="flex flex-col gap-6">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 p-5 bg-surface2 border border-border rounded-lg">
            <Field label={t('public.application.name')} value={`${booking.firstName} ${booking.lastName}`} />
            <Field label={t('public.application.email')} value={email} />
            <Field label={t('public.application.category')} value={booking.category?.name ?? '—'} />
            <Field label={t('public.application.bookedCharacterType')} value={booking.characterType ?? '—'} />
          </div>

          {notice && (
            <div className="p-4 bg-[#f0fff0] border border-[#c0e0c0] rounded text-[#225522] text-sm font-semibold" role="status">✓ {notice}</div>
          )}
          {accepted && (
            <div className="p-4 bg-[#f0fff0] border border-[#c0e0c0] rounded text-[#225522] text-sm font-semibold">
              ✓ {t('public.application.acceptedMulti')}
            </div>
          )}

          {apps.length > 0 && (
            <section>
              <div className="flex flex-wrap items-baseline justify-between gap-2 mb-3">
                <h2 className="font-semibold text-base">{t('public.application.yourApplications')}</h2>
                {!accepted && <span className="text-xs text-muted">{t('public.application.pendingOfMax', { count: pendingCount, max })}</span>}
              </div>
              <div className="flex flex-col gap-3">
                {apps.map((app, i) => (
                  <ApplicationCard key={app.id} app={app} number={i + 1} language={i18n.language}
                    active={mode?.kind === 'edit' && mode.app.id === app.id}
                    otherAccepted={!!accepted && accepted.id !== app.id}
                    onEdit={() => { setNotice(null); setMode({ kind: 'edit', app }) }}
                    onWithdraw={() => withdraw(app, i + 1)}
                    onUseAsTemplate={canAddMore ? () => { setNotice(null); setMode({ kind: 'new', template: app }) } : undefined} />
                ))}
              </div>
              {listError && <p className="text-[#c00] text-sm mt-2">{listError}</p>}
              {!accepted && mode?.kind !== 'new' && (
                canAddMore ? (
                  <button type="button" onClick={() => { setNotice(null); setMode({ kind: 'new' }) }}
                    className="mt-4 px-4 py-2.5 bg-[#a06000] border-0 rounded text-white text-sm font-semibold cursor-pointer">
                    + {t('public.application.addAnother')}
                  </button>
                ) : (
                  <p className="mt-4 text-sm text-muted">{t('public.application.limitReached', { max })}</p>
                )
              )}
            </section>
          )}

          {mode && !accepted && (
            <ApplicationForm key={mode.kind === 'edit' ? mode.app.id : `new-${mode.template?.id ?? ''}`}
              booking={booking} email={email} code={code} mode={mode}
              number={mode.kind === 'edit' ? apps.findIndex(a => a.id === mode.app.id) + 1 : apps.length + 1}
              onCancel={apps.length > 0 ? () => setMode(null) : undefined}
              onSaved={() => onSaved(mode.kind === 'edit')} />
          )}
        </div>
      )}
    </div>
  )
}

function statusStyle(status: string) {
  if (status === 'Accepted') return { background: '#f0fff0', borderColor: '#c0e0c0', color: '#225522' }
  if (status === 'Rejected') return { background: '#fff0f0', borderColor: '#e0c0c0', color: '#882222' }
  return { background: '#fffbe6', borderColor: '#e0d080', color: '#665500' }
}

function ApplicationCard({ app, number, language, active, otherAccepted, onEdit, onWithdraw, onUseAsTemplate }: {
  app: Application
  number: number
  language: string
  active: boolean
  otherAccepted: boolean
  onEdit: () => void
  onWithdraw: () => void
  onUseAsTemplate?: () => void
}) {
  const { t } = useTranslation()
  const st = statusStyle(app.status)
  const pending = app.status === 'Pending'
  return (
    <div className={`p-4 rounded-lg border border-border bg-surface ${active ? 'ring-2 ring-[#a06000]' : ''}`} style={{ opacity: otherAccepted ? 0.65 : 1 }}>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="font-semibold text-sm" style={{ overflowWrap: 'anywhere' }}>
            {t('public.application.numbered', { number })}{app.title ? ` · ${app.title}` : ''}
          </p>
          <p className="text-xs text-muted mt-0.5">
            {t('public.myBooking.applicationSubmittedAt', { date: new Date(app.createdAt).toLocaleDateString(language) })}
            {app.characterType ? ` · ${app.characterType}` : ''}
          </p>
        </div>
        <span className="text-xs font-semibold px-2 py-0.5 rounded border shrink-0" style={st}>
          {t(`public.application.status.${app.status}`, { defaultValue: app.status })}
        </span>
      </div>
      {app.reviewNote && app.status !== 'Pending' && <p className="text-sm text-muted mt-2">{app.reviewNote}</p>}
      {otherAccepted && pending && <p className="text-xs text-muted mt-2">{t('public.application.otherAcceptedHint')}</p>}
      <details className="mt-2">
        <summary className="text-xs text-muted cursor-pointer">{t('public.application.showText')}</summary>
        <div className="tiptap text-sm mt-2" style={{ minHeight: 0, padding: 0 }} dangerouslySetInnerHTML={{ __html: sanitizeHtml(app.description) }} />
        <div className="flex gap-2 flex-wrap mt-2">
          {imagesOf(app).filter(Boolean).map(url => (
            <a key={url!} href={url!} target="_blank" rel="noreferrer"><img src={url!} alt="" className="w-20 h-20 object-cover rounded" /></a>
          ))}
        </div>
      </details>
      {!otherAccepted && (pending || (app.status === 'Rejected' && onUseAsTemplate)) && (
        <div className="flex flex-wrap gap-2 mt-3">
          {pending && (
            <>
              <button type="button" onClick={onEdit}
                className="px-3 py-2 bg-[#a06000] border-0 rounded text-white text-sm font-semibold cursor-pointer">
                {t('public.application.edit')}
              </button>
              <button type="button" onClick={onWithdraw}
                className="px-3 py-2 bg-transparent border border-border rounded text-sm cursor-pointer">
                {t('public.application.withdraw')}
              </button>
            </>
          )}
          {app.status === 'Rejected' && onUseAsTemplate && (
            <button type="button" onClick={onUseAsTemplate}
              className="px-3 py-2 bg-transparent border border-border rounded text-sm cursor-pointer">
              {t('public.application.useAsTemplate')}
            </button>
          )}
        </div>
      )}
    </div>
  )
}

function ApplicationForm({ booking, email, code, mode, number, onCancel, onSaved }: {
  booking: BookingInfo
  email: string
  code: string
  mode: FormMode
  number: number
  onCancel?: () => void
  onSaved: () => void
}) {
  const { t } = useTranslation()
  const source = mode.kind === 'edit' ? mode.app : mode.template
  const isEdit = mode.kind === 'edit'

  // Wählbare Charaktertypen: die der Veranstaltung mit Bewerbung, der gebuchte Typ immer dabei
  const typeOptions = [...new Set([booking.characterType, source?.characterType, ...(booking.applicationCharacterTypes ?? [])]
    .filter((x): x is string => !!x))]
  const [title, setTitle] = useState(source?.title ?? '')
  const [characterType, setCharacterType] = useState(source?.characterType || booking.characterType || typeOptions[0] || '')
  const [images, setImages] = useState<(File | null)[]>([null, null, null])
  const [existingImages, setExistingImages] = useState<(string | null)[]>(source ? imagesOf(source) : [null, null, null])
  const [removedImages, setRemovedImages] = useState<boolean[]>([false, false, false])
  const [imageErrors, setImageErrors] = useState<(string | null)[]>([null, null, null])
  const [imageBusy, setImageBusy] = useState<boolean[]>([false, false, false])
  const [submitting, setSubmitting] = useState(false)
  const [submitError, setSubmitError] = useState<string | null>(null)

  const editor = useEditor({ extensions: [StarterKit], content: source?.description ?? '' })

  const setAt = <T,>(setter: Dispatch<SetStateAction<T[]>>, index: number, value: NoInfer<T>) =>
    setter(prev => prev.map((v, i) => i === index ? value : v))

  async function handleImageChange(index: number, file: File | null) {
    setAt(setImageErrors, index, null)
    if (!file) { setAt(setImages, index, null); return }
    setAt(setImageBusy, index, true)
    try {
      setAt(setImages, index, await prepareImage(file))
    } catch (e) {
      setAt(setImages, index, null)
      const reason = e instanceof ImagePrepFailure ? e.reason : 'unreadable'
      setAt(setImageErrors, index, reason === 'tooLarge'
        ? t('public.application.imageTooLarge', { size: (e as ImagePrepFailure).sizeMb, max: formatMb(MAX_IMAGE_BYTES) })
        : reason === 'unsupported' ? t('public.application.imageUnsupported', { name: file.name })
        : t('public.application.imageUnreadable', { name: file.name }))
    } finally {
      setAt(setImageBusy, index, false)
    }
  }

  // Fehlermeldung aus der Server-Antwort: zu große Anfrage (413, z. B. vom Proxy), zu viele Versuche (429) oder die
  // Meldung des Servers zu einem bestimmten Bild bzw. zur Höchstzahl.
  function describeSubmitError(err: unknown): string {
    const res = (err as { response?: { status?: number; data?: unknown } })?.response
    if (!res) return t('public.application.networkError')
    if (res.status === 413) return t('public.application.uploadTooLarge')
    if (res.status === 429) return t('public.application.tooManyAttempts')
    const data = res.data as { code?: string; image?: number; max?: number; error?: string } | string | undefined
    if (data && typeof data === 'object' && data.code) {
      const known: Record<string, string> = {
        imageTooLarge: t('public.application.serverImageTooLarge', { index: data.image, max: formatMb(MAX_IMAGE_BYTES) }),
        imageUnsupported: t('public.application.serverImageUnsupported', { index: data.image }),
        imageUnreadable: t('public.application.serverImageUnreadable', { index: data.image }),
        applicationLimit: t('public.application.limitReached', { max: data.max }),
      }
      return known[data.code] ?? data.error ?? t('public.application.submitFailed')
    }
    if (typeof data === 'string' && data.length < 300) return data
    return t('public.application.submitFailed')
  }

  async function handleSubmit() {
    if (!editor) return
    const description = editor.getHTML()
    if (!description || editor.isEmpty) {
      setSubmitError(t('public.application.descriptionRequired'))
      return
    }
    setSubmitting(true)
    setSubmitError(null)
    try {
      const form = new FormData()
      form.append('name', `${booking.firstName} ${booking.lastName}`)
      form.append('email', email)
      form.append('code', code)
      form.append('category', booking.category?.name ?? '')
      form.append('characterType', characterType)
      form.append('title', title.trim())
      form.append('description', description)
      if (isEdit) form.append('applicationId', mode.app.id)
      images.forEach((img, i) => { if (img) form.append(`image${i + 1}`, img) })
      if (isEdit) removedImages.forEach((removed, i) => { if (removed) form.append(`removeImage${i + 1}`, 'true') })
      if (!isEdit && mode.template) {
        form.append('reuseFromId', mode.template.id)
        existingImages.forEach((url, i) => { if (url && !images[i]) form.append(`reuseImage${i + 1}`, 'true') })
      }
      await apiClient.post('/character-applications', form, { headers: { 'Content-Type': 'multipart/form-data' } })
      onSaved()
    } catch (err) {
      setSubmitError(describeSubmitError(err))
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <section className="flex flex-col gap-6 p-4 sm:p-5 border border-border rounded-lg bg-surface2" aria-label={t('public.application.formTitle')}>
      <div>
        <h2 className="font-semibold text-base">
          {isEdit ? t('public.application.editTitle', { number }) : t('public.application.newTitle', { number })}
        </h2>
        {isEdit && <p className="text-sm text-muted mt-1">{t('public.application.pendingEditable')}</p>}
        {!isEdit && mode.template && <p className="text-sm text-muted mt-1">{t('public.application.templateHint')}</p>}
      </div>

      <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
        <label className="flex flex-col gap-1">
          <span className="text-sm text-muted font-semibold">{t('public.application.titleLabel')}</span>
          <input value={title} onChange={e => setTitle(e.target.value)} maxLength={120}
            placeholder={t('public.application.titlePlaceholder')}
            className="px-3 py-2 border border-border rounded bg-surface text-content" />
        </label>
        <label className="flex flex-col gap-1">
          <span className="text-sm text-muted font-semibold">{t('public.application.characterType')}</span>
          {typeOptions.length > 1 ? (
            <select value={characterType} onChange={e => setCharacterType(e.target.value)}
              className="px-3 py-2 border border-border rounded bg-surface text-content">
              {typeOptions.map(o => <option key={o} value={o}>{o}</option>)}
            </select>
          ) : (
            <span className="px-3 py-2 text-sm font-semibold">{characterType || '—'}</span>
          )}
        </label>
      </div>

      <div>
        <label className="block text-sm text-muted mb-1 font-semibold">{t('public.application.descriptionLabel')}</label>
        <p className="text-sm text-muted mb-3">{t('public.application.descriptionHint')}</p>
        <div className="border border-border rounded-lg overflow-hidden bg-surface">
          <EditorToolbar editor={editor} />
          <EditorContent editor={editor} className="tiptap min-h-[200px] p-4" />
        </div>
      </div>

      <div>
        <label className="block text-sm text-muted mb-1 font-semibold">{t('public.application.imagesLabel')}</label>
        <p className="text-xs text-muted mb-2">{t('public.application.imagesHint', { max: formatMb(MAX_IMAGE_BYTES) })}</p>
        <div className="flex flex-col gap-3">
          {[0, 1, 2].map(i => (
            <ImageSlot key={i} index={i} file={images[i]} existingUrl={existingImages[i]} error={imageErrors[i]} busy={imageBusy[i]}
              onChange={f => handleImageChange(i, f)}
              onRemoveExisting={() => { setAt(setExistingImages, i, null); setAt(setRemovedImages, i, true) }} />
          ))}
        </div>
      </div>

      {submitError && <p className="text-[#c00] text-sm">{submitError}</p>}

      <div className="flex flex-wrap gap-3">
        <button onClick={handleSubmit} disabled={submitting || imageBusy.some(Boolean)}
          className="flex-1 min-w-[200px] py-3 bg-red text-white border-0 rounded-lg text-base font-bold cursor-pointer disabled:opacity-60">
          {submitting ? t('public.application.submitting') : isEdit ? t('public.application.saveChanges') : t('public.application.submit')}
        </button>
        {onCancel && (
          <button type="button" onClick={onCancel}
            className="px-5 py-3 bg-transparent border border-border rounded-lg text-base cursor-pointer">
            {t('public.application.cancel')}
          </button>
        )}
      </div>
    </section>
  )
}

function Field({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <p className="text-xs text-muted mb-0.5">{label}</p>
      <p className="font-semibold text-sm" style={{ overflowWrap: 'anywhere' }}>{value}</p>
    </div>
  )
}

function ImageSlot({ index, file, existingUrl, error, busy, onChange, onRemoveExisting }: {
  index: number
  file: File | null
  existingUrl: string | null
  error: string | null
  busy: boolean
  onChange: (f: File | null) => void
  onRemoveExisting: () => void
}) {
  const { t } = useTranslation()
  const preview = file ? URL.createObjectURL(file) : existingUrl
  return (
    <div className="flex items-center gap-4 p-3 border border-border rounded-lg bg-surface">
      {preview ? (
        <img src={preview} alt="" className="w-20 h-20 object-cover rounded" />
      ) : (
        <div className="w-20 h-20 bg-surface2 rounded flex items-center justify-center text-muted text-xs text-center">
          {t('public.application.imageSlot', { index: index + 1 })}
        </div>
      )}
      <div className="flex flex-col gap-2">
        <label className="text-sm cursor-pointer text-red underline">
          {file || existingUrl ? t('public.registration.changePhoto') : t('public.registration.choosePhoto')}
          <input
            type="file" accept="image/*" className="hidden"
            onChange={e => { onChange(e.target.files?.[0] ?? null); e.target.value = '' }}
          />
        </label>
        {file && (
          <button
            onClick={() => onChange(null)}
            className="text-sm text-muted bg-transparent border-0 p-0 cursor-pointer text-left"
          >
            {t('public.registration.remove')}
          </button>
        )}
        {!file && existingUrl && (
          <button onClick={onRemoveExisting} className="text-sm text-muted bg-transparent border-0 p-0 cursor-pointer text-left">
            {t('public.registration.remove')}
          </button>
        )}
        {busy && <span className="text-xs text-muted">{t('public.application.imageProcessing')}</span>}
        {file && !busy && <span className="text-xs text-muted">{file.name} · {formatMb(file.size)} MB</span>}
        {error && <span className="text-xs text-[#c00]">{error}</span>}
      </div>
    </div>
  )
}

function EditorToolbar({ editor }: { editor: ReturnType<typeof useEditor> }) {
  if (!editor) return null
  const btn = (active: boolean) =>
    `px-2 py-1 text-sm border-0 rounded cursor-pointer ${active ? 'bg-red text-white' : 'bg-surface2 text-content'}`
  return (
    <div className="flex gap-1 p-2 border-b border-border flex-wrap">
      <button type="button" onClick={() => editor.chain().focus().toggleBold().run()} className={btn(editor.isActive('bold'))}>B</button>
      <button type="button" onClick={() => editor.chain().focus().toggleItalic().run()} className={btn(editor.isActive('italic'))}>I</button>
      <button type="button" onClick={() => editor.chain().focus().toggleBulletList().run()} className={btn(editor.isActive('bulletList'))}>•</button>
      <button type="button" onClick={() => editor.chain().focus().toggleOrderedList().run()} className={btn(editor.isActive('orderedList'))}>1.</button>
      <button type="button" onClick={() => editor.chain().focus().toggleHeading({ level: 2 }).run()} className={btn(editor.isActive('heading', { level: 2 }))}>H2</button>
    </div>
  )
}
