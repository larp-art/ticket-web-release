import { useState, useEffect, useRef, useCallback } from 'react'
import { useParams, useNavigate, Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import Modal from '../../components/ui/Modal'
import { useDialogs } from '../../components/ui/DialogProvider'
import type { ApiError } from '../../types'
import { errorText } from '../../utils/errorText'
import InfomailPersonPicker, { type InfomailRecipients } from '../../components/admin/InfomailPersonPicker'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { useAdminEvents } from '../../hooks/useAdminEvents'
import { EventRight, useEventAccess } from '../../hooks/useEventAccess'
import RichTextEditor, { RichTextEditorHandle } from '../../components/RichTextEditor'
import { Translatable } from '../../components/admin/LocalizedField'
import { formatDate } from '../../utils/format'
import { INFOMAIL_VARIABLES, INFOMAIL_VARIABLE_GROUPS, infomailSample } from '../../utils/infomailVariables'
import { eventDate } from '../../utils/eventDate'

// Eine Infomail auf einer Seite: Betreff und Empfänger, Textblöcke (jeder für alle oder nur bestimmte Tickettypen),
// Live-Vorschau, Testmail und Versand. Gespeichert wird automatisch. Abbildung auf die Datenbank: InfomailController.

// usedIn: andere Infomails, die denselben Block verwenden (gemeinsamer Block — Änderungen gelten überall)
interface Block { id: string; title: string; html: string; ticketTypes: string[]; usedIn: string[] }
interface EditorDto { id: string; subject: string; audience: string[]; blocks: Block[] }
interface LibraryBlock { id: string; source: string; title: string; html: string }

type SaveState = 'saved' | 'dirty' | 'saving' | 'error'

const card = 'bg-ac-surface border border-ac-line-soft rounded-lg p-4 md:p-5'
const stepTitle = 'flex items-center gap-2 text-[15px] font-semibold text-fg-strong m-0 mb-1'
const stepNo = 'inline-flex items-center justify-center w-6 h-6 rounded-full bg-ac-line-soft text-fg-normal text-[12px] font-bold'
const hint = 'text-[13px] text-fg-muted m-0'
const blockTitleCls = 'w-full min-w-0 bg-transparent border-0 text-[14px] text-fg-strong font-semibold outline-none placeholder:text-fg-faint placeholder:font-normal'
const input = 'w-full px-3 py-2 bg-ac-bg border border-ac-line-mid rounded text-fg-strong text-sm box-border'
const smallBtn = 'px-3 py-[5px] bg-ac-overlay border border-ac-line-mid rounded-[5px] text-fg-strong text-[13px] cursor-pointer font-inherit hover:bg-ac-line-soft disabled:opacity-50 disabled:cursor-default'
const primaryBtn = 'px-4 py-2 bg-[#2f6f3f] border-0 rounded-[6px] text-white text-[13px] font-semibold cursor-pointer font-inherit hover:bg-[#378049] disabled:opacity-50 disabled:cursor-default'

const newId = () => (typeof crypto !== 'undefined' && 'randomUUID' in crypto)
  ? crypto.randomUUID()
  : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
      const r = Math.random() * 16 | 0
      return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16)
    })

// Auswahl "Alle" oder einzelne Tickettypen (für Empfänger der Mail und Sichtbarkeit eines Blocks).
function TicketTypeChips({ all, value, onChange, allLabel }: {
  all: string[]; value: string[]; onChange: (v: string[]) => void; allLabel: string
}) {
  const chip = (active: boolean) =>
    `px-3 py-[3px] rounded-full text-[12px] border cursor-pointer font-inherit ${active ? 'bg-ac-success-line border-ac-success-strong text-fg-success-soft' : 'bg-ac-raised border-ac-line-mid text-fg-soft hover:border-ac-fill-dim'}`
  const known = [...all, ...value.filter(v => !all.includes(v))]
  return (
    <div className="flex flex-wrap gap-[6px]">
      <button type="button" className={chip(value.length === 0)} onClick={() => onChange([])}>{allLabel}</button>
      {known.map(tt => (
        <button key={tt} type="button" className={chip(value.includes(tt))}
          onClick={() => onChange(value.includes(tt) ? value.filter(v => v !== tt) : [...value, tt])}>
          {tt}
        </button>
      ))}
    </div>
  )
}

function PlaceholderMenu({ onInsert }: { onInsert: (key: string) => void }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    const close = (e: MouseEvent) => { if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [open])
  return (
    <div ref={ref} className="relative">
      <button type="button" className={smallBtn} onMouseDown={e => { e.preventDefault(); setOpen(o => !o) }}>
        {'{ }'} {t('admin.infomailEditor.insertPlaceholder')}
      </button>
      {open && (
        <div className="absolute z-30 right-0 mt-1 w-[300px] max-h-[360px] overflow-y-auto bg-ac-surface border border-ac-line rounded-lg p-3 shadow-[0_8px_24px_rgba(0,0,0,0.5)]">
          {INFOMAIL_VARIABLE_GROUPS.map(g => (
            <div key={g} className="mb-3 last:mb-0">
              <div className="text-[10px] uppercase tracking-[0.08em] text-fg-subtle mb-1">{t(`admin.infomailEditor.groups.${g}`)}</div>
              {INFOMAIL_VARIABLES.filter(v => v.groupKey === g).map(v => (
                <button key={v.key} type="button"
                  onMouseDown={e => { e.preventDefault(); onInsert(v.key); setOpen(false) }}
                  className="flex w-full items-baseline justify-between gap-2 px-2 py-[5px] rounded bg-transparent border-0 cursor-pointer text-left font-inherit hover:bg-ac-overlay">
                  <span className="text-[13px] text-fg-strong">{t(`admin.infomailEditor.variables.${v.labelKey}`)}</span>
                  <span className="text-[11px] text-fg-muted truncate">{t('admin.infomailEditor.example', { sample: infomailSample(v, t) })}</span>
                </button>
              ))}
            </div>
          ))}
        </div>
      )}
    </div>
  )
}

function BlockCard({ block, index, count, ticketTypes, onChange, onMove, onDuplicate, onDetach, onRemove }: {
  block: Block; index: number; count: number; ticketTypes: string[]
  onChange: (patch: Partial<Block>) => void; onMove: (dir: -1 | 1) => void; onDuplicate: () => void; onDetach: () => void; onRemove: () => void
}) {
  const { t } = useTranslation()
  const editorRef = useRef<RichTextEditorHandle>(null)
  const [showVisibility, setShowVisibility] = useState(block.ticketTypes.length > 0)
  const visibilityLabel = block.ticketTypes.length === 0
    ? t('admin.infomailEditor.visibleForAll')
    : t('admin.infomailEditor.visibleForSome', { types: block.ticketTypes.join(', ') })
  return (
    <div className="border border-ac-line rounded-lg bg-ac-sunken overflow-hidden">
      {/* Handy: Blocktitel über die ganze Breite, Knöpfe in der Zeile darunter */}
      <div className="flex flex-wrap md:flex-nowrap items-center gap-2 px-3 py-2 bg-ac-raised border-b border-ac-line-soft">
        <span className="text-[12px] text-fg-subtle w-5 text-center">{index + 1}</span>
        <Translatable source={block.title} className="flex-1 min-w-0 max-md:basis-[calc(100%-2.5rem)]" inputClassName={blockTitleCls}>
          <input value={block.title} onChange={e => onChange({ title: e.target.value })}
            placeholder={t('admin.infomailEditor.blockTitlePlaceholder')} className={blockTitleCls} />
        </Translatable>
        <button type="button" title={t('admin.infomailEditor.moveUp')} disabled={index === 0} onClick={() => onMove(-1)} className={`${smallBtn} max-md:ml-auto`}>↑</button>
        <button type="button" title={t('admin.infomailEditor.moveDown')} disabled={index === count - 1} onClick={() => onMove(1)} className={smallBtn}>↓</button>
        <button type="button" title={t('admin.infomailEditor.duplicateBlock')} onClick={onDuplicate} className={smallBtn}>⧉</button>
        <button type="button" title={t('admin.infomailEditor.removeBlock')} onClick={onRemove} className={`${smallBtn} text-fg-danger`}>×</button>
      </div>
      <div className="px-3 pt-2 pb-1 flex flex-wrap items-center gap-2">
        <button type="button" onClick={() => setShowVisibility(s => !s)}
          className={`px-3 py-[3px] rounded-full text-[12px] border cursor-pointer font-inherit ${block.ticketTypes.length ? 'bg-ac-warning-bg-strong border-ac-warning-strong text-fg-warning-soft' : 'bg-ac-raised border-ac-line-mid text-fg-soft'}`}>
          👁 {visibilityLabel} ▾
        </button>
        <div className="flex-1" />
        <PlaceholderMenu onInsert={key => editorRef.current?.insertContent(key)} />
      </div>
      {block.usedIn.length > 0 && (
        <div className="mx-3 mb-2 px-3 py-2 rounded-md border border-ac-info-strong bg-ac-info-bg text-[12px] text-fg-info-soft flex flex-wrap items-center gap-x-3 gap-y-1">
          <span>🔗 {t('admin.infomailEditor.sharedHint', { names: block.usedIn.map(n => `„${n}“`).join(', ') })}</span>
          <button type="button" onClick={onDetach} className="bg-transparent border-0 p-0 underline cursor-pointer text-fg-strong font-inherit text-[12px]">
            {t('admin.infomailEditor.sharedDetach')}
          </button>
        </div>
      )}
      {showVisibility && (
        <div className="px-3 pb-2">
          <p className="text-[12px] text-fg-muted m-0 mb-[6px]">{t('admin.infomailEditor.visibilityHint')}</p>
          <TicketTypeChips all={ticketTypes} value={block.ticketTypes} onChange={v => onChange({ ticketTypes: v })}
            allLabel={t('admin.infomailEditor.everyone')} />
        </div>
      )}
      <RichTextEditor ref={editorRef} value={block.html} onChange={html => onChange({ html })} minHeight={120} />
      {/* Übersetzung des Blockinhalts (HTML); die Mail geht in der Sprache der Empfänger raus */}
    </div>
  )
}

function LibraryModal({ templateId, onPick, onClose }: { templateId: string; onPick: (b: LibraryBlock) => void; onClose: () => void }) {
  const { t } = useTranslation()
  const { data, isLoading } = useQuery<LibraryBlock[]>({
    queryKey: ['infomail-block-library', templateId],
    queryFn: () => apiClient.get('/infomails/block-library', { params: { exceptTemplateId: templateId } }).then(r => r.data),
  })
  const sources = [...new Set((data ?? []).map(b => b.source))]
  return (
    <Modal onClose={onClose} title={t('admin.infomailEditor.libraryTitle')} size="lg">
      <div className="flex flex-col gap-4">
        <p className={hint}>{t('admin.infomailEditor.libraryHint')}</p>
        {isLoading && <p className={hint}>…</p>}
        {!isLoading && sources.length === 0 && <p className={hint}>{t('admin.infomailEditor.libraryEmpty')}</p>}
        {sources.map(src => (
          <div key={src}>
            <div className="text-[11px] uppercase tracking-[0.08em] text-fg-muted mb-2">{src}</div>
            <div className="flex flex-col gap-2">
              {(data ?? []).filter(b => b.source === src).map((b, i) => (
                <div key={i} className="border border-ac-line-soft rounded-lg p-3 bg-ac-sunken flex gap-3 items-start">
                  <div className="flex-1 min-w-0">
                    <div className="text-[13px] font-semibold text-fg-strong mb-1">{b.title || t('admin.infomailEditor.untitled')}</div>
                    {/* Fremdes HTML nur abgeschottet anzeigen (sandbox ohne Rechte: kein Skript, kein Zugriff auf die Anmeldung) */}
                    <iframe sandbox="" title={b.title || t('admin.infomailEditor.untitled')} className="w-full h-[72px] border-0 bg-white rounded"
                      srcDoc={`<style>body{margin:6px;font:12px sans-serif;color:#333}*{margin:0}</style>${b.html}`} />
                  </div>
                  <button type="button" onClick={() => onPick(b)} className={smallBtn}>{t('admin.infomailEditor.take')}</button>
                </div>
              ))}
            </div>
          </div>
        ))}
      </div>
    </Modal>
  )
}

export default function InfomailDesignerPage() {
  const { id = '' } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const { t } = useTranslation()
  const { confirm } = useDialogs()

  const [subject, setSubject] = useState('')
  const [audience, setAudience] = useState<string[]>([])
  const [blocks, setBlocks] = useState<Block[]>([])
  const [loaded, setLoaded] = useState(false)
  const [saveState, setSaveState] = useState<SaveState>('saved')
  const [libraryOpen, setLibraryOpen] = useState(false)

  // Vorschau
  const [viewAs, setViewAs] = useState('sample:')
  const [previewHtml, setPreviewHtml] = useState('')
  const [previewIsRecipient, setPreviewIsRecipient] = useState(true)

  // Versand an Teilnehmende nur Admin; echte Anmeldungen (Empfängerliste, Vorschau) nur, wer alle Anmeldungen sehen darf.
  // Mit dem Recht "Infomails" allein: Vorlage bearbeiten, Vorschau mit Beispieldaten, Testmail an sich selbst.
  const { data: perms } = useMyPermissions()
  const isAdmin = !!perms?.isAdmin
  const access = useEventAccess()
  // Mit der Freigabe "Infomails" auch in diesen Veranstaltungen
  const canSeeParticipants = isAdmin || !!perms?.canViewAll || access.hasAny(EventRight.Infomails)

  // Versand
  const [eventSlug, setEventSlug] = useState(() => { try { return localStorage.getItem('infomail.eventSlug') ?? '' } catch { return '' } })
  const [sendMsg, setSendMsg] = useState<{ ok: boolean; text: string } | null>(null)

  // Immer frisch vom Server laden und erst dann anzeigen — ein Stand aus dem Zwischenspeicher würde beim nächsten automatischen
  // Speichern neuere Änderungen überschreiben (genau das passierte, wenn man eine Infomail ein zweites Mal öffnete).
  const { data: editor, isFetchedAfterMount } = useQuery<EditorDto>({
    queryKey: ['infomail-editor', id],
    queryFn: () => apiClient.get(`/infomails/templates/${id}/editor`).then(r => r.data),
    enabled: !!id,
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
  })
  const { data: ticketTypes = [] } = useQuery<string[]>({
    queryKey: ['infomail-ticket-types'],
    queryFn: () => apiClient.get('/infomails/ticket-types').then(r => r.data),
  })
  const canSend = isAdmin || access.has(eventSlug, EventRight.Infomails)
  const { data: allEvents = [] } = useAdminEvents({ enabled: canSeeParticipants })
  const events = allEvents.filter(e => isAdmin || !!perms?.canViewAll || access.has(e.slug, EventRight.Infomails))

  useEffect(() => {
    if (editor && isFetchedAfterMount && !loaded) {
      setSubject(editor.subject)
      setAudience(editor.audience)
      setBlocks(editor.blocks.map(b => ({ ...b, title: b.title ?? '', html: b.html ?? '', ticketTypes: b.ticketTypes ?? [], usedIn: b.usedIn ?? [] })))
      if (editor.audience.length) setViewAs(`sample:${editor.audience[0]}`)
      setLoaded(true)
    }
  }, [editor, isFetchedAfterMount, loaded])

  // ── Automatisch speichern (800 ms nach der letzten Änderung; immer der neueste Stand) ─────────────
  const latest = useRef({ subject, audience, blocks })
  latest.current = { subject, audience, blocks }
  const version = useRef(0)
  const saveTimer = useRef<ReturnType<typeof setTimeout> | null>(null)

  const save = useCallback(async () => {
    if (saveTimer.current) { clearTimeout(saveTimer.current); saveTimer.current = null }
    const v = version.current
    setSaveState('saving')
    try {
      await apiClient.put(`/infomails/templates/${id}/editor`, latest.current)
      if (version.current === v) setSaveState('saved')
      qc.invalidateQueries({ queryKey: ['infomail-templates'] })
      qc.invalidateQueries({ queryKey: ['infomail-recipients', id] })
    } catch {
      setSaveState('error')
    }
  }, [id, qc])

  function touch() {
    version.current++
    setSaveState('dirty')
    if (saveTimer.current) clearTimeout(saveTimer.current)
    saveTimer.current = setTimeout(save, 800)
  }
  useEffect(() => () => { if (saveTimer.current) clearTimeout(saveTimer.current) }, [])

  function updateBlock(blockId: string, patch: Partial<Block>) {
    setBlocks(prev => prev.map(b => b.id === blockId ? { ...b, ...patch } : b)); touch()
  }
  function addBlock(b?: Partial<Block>) {
    setBlocks(prev => [...prev, { id: b?.id ?? newId(), title: b?.title ?? '', html: b?.html ?? '', ticketTypes: [], usedIn: b?.usedIn ?? [] }]); touch()
  }
  function moveBlock(index: number, dir: -1 | 1) {
    setBlocks(prev => {
      const next = [...prev]; const j = index + dir
      if (j < 0 || j >= next.length) return prev
      ;[next[index], next[j]] = [next[j], next[index]]
      return next
    }); touch()
  }
  function duplicateBlock(index: number) {
    setBlocks(prev => { const next = [...prev]; next.splice(index + 1, 0, { ...prev[index], id: newId(), usedIn: [] }); return next }); touch()
  }
  // Gemeinsamen Block lösen: neue Id = eigene Kopie in dieser Infomail, die anderen Infomails behalten den bisherigen Text.
  function detachBlock(index: number) {
    setBlocks(prev => prev.map((b, i) => (i === index ? { ...b, id: newId(), usedIn: [] } : b))); touch()
  }
  async function removeBlock(index: number) {
    const b = blocks[index]
    if ((b.html.replace(/<[^>]*>/g, '').trim() || b.title.trim()) && !(await confirm({ message: t('admin.infomailEditor.removeConfirm'), danger: true }))) return
    setBlocks(prev => prev.filter((_, i) => i !== index)); touch()
  }

  async function finish() {
    if (saveState !== 'saved') await save()
    navigate('/admin/infomails')
  }

  // ── Vorschau (ungespeicherter Stand, 400 ms verzögert) ────────────────────────────────────────────
  useEffect(() => {
    if (!loaded) return
    const timer = setTimeout(async () => {
      const [kind, value] = [viewAs.slice(0, viewAs.indexOf(':')), viewAs.slice(viewAs.indexOf(':') + 1)]
      try {
        const res = await apiClient.post<{ html: string; isRecipient: boolean }>('/infomails/preview', {
          subject, audience, blocks,
          ticketType: kind === 'sample' ? value : null,
          registrationId: kind === 'reg' ? value : null,
        })
        setPreviewHtml(res.data.html)
        setPreviewIsRecipient(res.data.isRecipient)
      } catch { /* Vorschau ist optional */ }
    }, 400)
    return () => clearTimeout(timer)
  }, [subject, audience, blocks, viewAs, loaded])

  // ── Versand ───────────────────────────────────────────────────────────────────────────────────────
  useEffect(() => { try { localStorage.setItem('infomail.eventSlug', eventSlug) } catch { /* egal */ } }, [eventSlug])
  const { data: recipients } = useQuery<InfomailRecipients>({
    queryKey: ['infomail-recipients', id, eventSlug],
    queryFn: () => apiClient.get(`/infomails/templates/${id}/recipients`, { params: { eventSlug } }).then(r => r.data),
    enabled: !!id && !!eventSlug && canSeeParticipants,
  })

  const testMut = useMutation({
    mutationFn: async () => {
      if (saveState !== 'saved') await save()
      const [kind, value] = [viewAs.slice(0, viewAs.indexOf(':')), viewAs.slice(viewAs.indexOf(':') + 1)]
      return apiClient.post<{ to: string }>(`/infomails/templates/${id}/test-mail`, {
        ticketType: kind === 'sample' ? value : null, registrationId: kind === 'reg' ? value : null,
      })
    },
    onSuccess: res => setSendMsg({ ok: true, text: t('admin.infomailEditor.testSent', { to: res.data.to }) }),
    onError: (err: unknown) => {
      // Nur beim Mailfehler nennt der Server den Grund (SMTP-Antwort), sonst reicht der allgemeine Text
      const detail = (err as ApiError).response?.data?.code === 'mail_failed' ? errorText(err) : undefined
      setSendMsg({ ok: false, text: t('admin.infomailEditor.testFailed') + (detail ? ` ${detail}` : '') })
    },
  })
  const broadcastMut = useMutation({
    mutationFn: async (sendToAll: boolean) => {
      if (saveState !== 'saved') await save()
      return apiClient.post<{ queued: number; skipped: number }>(`/events/${eventSlug}/infomail-broadcast`, { templateId: id, sendToAll })
    },
    onSuccess: res => {
      setSendMsg({ ok: true, text: t('admin.infomailEditor.queued', { count: res.data.queued }) })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      qc.invalidateQueries({ queryKey: ['infomail-recipients', id] })
    },
    onError: () => setSendMsg({ ok: false, text: t('admin.infomailEditor.sendFailed') }),
  })

  const [selectedPeople, setSelectedPeople] = useState<string[]>([])
  useEffect(() => { setSelectedPeople([]) }, [eventSlug])
  const singleMut = useMutation({
    mutationFn: async (registrationIds: string[]) => {
      if (saveState !== 'saved') await save()
      return apiClient.post<{ queued: number; skipped: number; noContent: string[] }>(`/events/${eventSlug}/infomail-broadcast`, { templateId: id, sendToAll: false, registrationIds })
    },
    onSuccess: res => {
      const { queued, noContent } = res.data
      const parts = [
        ...(queued > 0 ? [t('admin.infomailEditor.queued', { count: queued })] : []),
        ...(noContent.length > 0 ? [t('admin.infomailEditor.singleNoContent', { names: noContent.join(', ') })] : []),
      ]
      setSendMsg({ ok: queued > 0 && noContent.length === 0, text: parts.join(' ') || t('admin.infomailEditor.sendFailed') })
      setSelectedPeople([])
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
      qc.invalidateQueries({ queryKey: ['infomail-recipients', id] })
    },
    onError: () => setSendMsg({ ok: false, text: t('admin.infomailEditor.sendFailed') }),
  })

  const newRecipients = recipients ? recipients.total - recipients.alreadySent : 0
  const previewTypes = audience.length ? audience : ticketTypes
  // Beispiel-Ansicht immer auf einen Tickettyp, der die Mail auch bekommt (nach Änderung der Empfänger)
  useEffect(() => {
    if (!viewAs.startsWith('sample:') || !audience.length) return
    if (!audience.includes(viewAs.slice(7))) setViewAs(`sample:${audience[0]}`)
  }, [audience, viewAs])
  const statusText = { saved: t('admin.infomailEditor.saved'), dirty: t('admin.infomailEditor.unsaved'), saving: t('admin.infomailEditor.saving'), error: t('admin.infomailEditor.saveError') }[saveState]

  if (!loaded) return <div className="max-w-[1400px] mx-auto p-4 sm:px-6 sm:py-8 text-fg-muted">…</div>

  return (
    <div className="max-w-[1400px] mx-auto w-full p-4 sm:px-6 sm:py-6">
      {/* Kopfzeile; Handy: Betreff als Überschrift in eigener Zeile */}
      <div className="flex items-center gap-3 mb-5 flex-wrap">
        <Link to="/admin/infomails" className="px-4 py-[6px] bg-ac-overlay border border-ac-line-strong rounded-[7px] text-fg-strong text-[13px] font-medium no-underline">
          ← {t('admin.infomails.title')}
        </Link>
        <h1 className="m-0 text-[20px] flex-1 min-w-0 truncate max-md:order-first max-md:basis-full max-md:whitespace-normal">{subject || t('admin.infomailEditor.untitled')}</h1>
        <span className={`text-[12px] max-md:ml-auto ${saveState === 'error' ? 'text-fg-danger-strong' : saveState === 'saved' ? 'text-fg-success-soft' : 'text-fg-soft'}`}>{statusText}</span>
        <button type="button" onClick={finish} className={primaryBtn}>{t('admin.infomailEditor.done')}</button>
      </div>

      {/* Handy: Hinweis, dass der Designer für den Computer gedacht ist */}
      <p className="md:hidden text-[13px] text-fg-caution bg-ac-warning-bg border border-ac-warning-line rounded-lg px-3 py-2 m-0 mb-4">
        {t('admin.infomailEditor.mobileHint')}
      </p>

      <div className="grid gap-6 items-start grid-cols-1 lg:grid-cols-[minmax(0,1fr)_minmax(360px,460px)]">
        <div className="flex flex-col gap-5 min-w-0">
          {/* 1 Betreff & Empfänger */}
          <section className={card}>
            <h2 className={stepTitle}><span className={stepNo}>1</span>{t('admin.infomailEditor.step1')}</h2>
            <p className={`${hint} mb-4`}>{t('admin.infomailEditor.step1Hint')}</p>
            <label className="block text-[12px] text-fg-soft mb-1">{t('admin.infomailEditor.subject')}</label>
            <Translatable source={subject} inputClassName={input}>
              <input value={subject} onChange={e => { setSubject(e.target.value); touch() }} className={input}
                placeholder={t('admin.infomailEditor.subjectPlaceholder')} />
            </Translatable>
            <div className="mb-4" />
            <label className="block text-[12px] text-fg-soft mb-[6px]">{t('admin.infomailEditor.audience')}</label>
            <TicketTypeChips all={ticketTypes} value={audience} onChange={v => { setAudience(v); touch() }}
              allLabel={t('admin.infomailEditor.allParticipants')} />
            <p className="text-[12px] text-fg-muted mt-2 mb-0">{t('admin.infomailEditor.audienceHint')}</p>
          </section>

          {/* 2 Inhalt */}
          <section className={card}>
            <h2 className={stepTitle}><span className={stepNo}>2</span>{t('admin.infomailEditor.step2')}</h2>
            <p className={`${hint} mb-4`}>{t('admin.infomailEditor.step2Hint')}</p>
            <div className="flex flex-col gap-4">
              {blocks.length === 0 && (
                <div className="border border-dashed border-ac-line-mid rounded-lg p-6 text-center text-[13px] text-fg-muted">
                  {t('admin.infomailEditor.noBlocks')}
                </div>
              )}
              {blocks.map((b, i) => (
                <BlockCard key={b.id} block={b} index={i} count={blocks.length} ticketTypes={ticketTypes}
                  onChange={patch => updateBlock(b.id, patch)} onMove={dir => moveBlock(i, dir)}
                  onDuplicate={() => duplicateBlock(i)} onDetach={() => detachBlock(i)} onRemove={() => removeBlock(i)} />
              ))}
            </div>
            <div className="flex gap-2 mt-4 flex-wrap">
              <button type="button" onClick={() => addBlock()} className={smallBtn}>+ {t('admin.infomailEditor.addBlock')}</button>
              <button type="button" onClick={() => setLibraryOpen(true)} className={smallBtn}>⤓ {t('admin.infomailEditor.fromLibrary')}</button>
            </div>
          </section>

          {/* 3 Versenden */}
          <section className={card}>
            <h2 className={stepTitle}><span className={stepNo}>3</span>{t('admin.infomailEditor.step3')}</h2>
            <p className={`${hint} mb-4`}>{isAdmin || access.hasAny(EventRight.Infomails) ? t('admin.infomailEditor.step3Hint') : t('admin.infomailEditor.step3HintNoSend')}</p>
            {canSeeParticipants && <>
              <label className="block text-[12px] text-fg-soft mb-1">{t('admin.infomailEditor.event')}</label>
              <select value={eventSlug} onChange={e => {
                setEventSlug(e.target.value)
                setSendMsg(null)
                // Eine Anmeldung als Vorschau gehört zur bisherigen Veranstaltung
                setViewAs(v => v.startsWith('reg:') ? 'sample:' : v)
              }} className={`${input} mb-3`}>
                <option value="">{t('admin.infomailEditor.chooseEvent')}</option>
                {[...events].sort((a, b) => b.startDate.localeCompare(a.startDate)).map(ev => (
                  <option key={ev.slug} value={ev.slug}>{ev.title} ({formatDate(eventDate(ev.startDate))})</option>
                ))}
              </select>
            </>}
            {eventSlug && recipients && (
              <p className="text-[13px] text-fg-normal m-0 mb-3">
                {t('admin.infomailEditor.recipientCount', { count: recipients.total })}
                {recipients.alreadySent > 0 && <> {t('admin.infomailEditor.alreadySentCount', { count: recipients.alreadySent })}</>}
              </p>
            )}
            <div className="flex gap-2 flex-wrap">
              <button type="button" onClick={() => testMut.mutate()} disabled={testMut.isPending} className={smallBtn}>
                ✉ {t('admin.infomailEditor.sendTest')}
              </button>
              {canSend && <button type="button" disabled={!eventSlug || !recipients || newRecipients === 0 || broadcastMut.isPending}
                onClick={async () => { if (await confirm(t('admin.infomailEditor.confirmSendNew', { count: newRecipients }))) broadcastMut.mutate(false) }}
                className={primaryBtn}>
                {!eventSlug || !recipients ? t('admin.infomailEditor.sendNoEvent')
                  : newRecipients === 0 && recipients.total > 0 ? t('admin.infomailEditor.allReceived')
                  : t('admin.infomailEditor.sendNew', { count: newRecipients })}
              </button>}
              {canSend && recipients && recipients.alreadySent > 0 && (
                <button type="button" disabled={broadcastMut.isPending}
                  onClick={async () => { if (await confirm(t('admin.infomailEditor.confirmSendAll', { count: recipients.total }))) broadcastMut.mutate(true) }}
                  className={smallBtn}>
                  {t('admin.infomailEditor.sendAll', { count: recipients.total })}
                </button>
              )}
            </div>
            <p className="text-[12px] text-fg-muted mt-3 mb-0">{t('admin.infomailEditor.testHint')}</p>
            {canSend && eventSlug && recipients && (
              <div className="mt-4 pt-4 border-t border-ac-line-soft">
                <h3 className="text-[13px] font-semibold text-fg-strong m-0 mb-1">{t('admin.infomailEditor.singleTitle')}</h3>
                <p className={`${hint} mb-2`}>{t('admin.infomailEditor.singleHint')}</p>
                <InfomailPersonPicker recipients={recipients} selected={selectedPeople} onChange={setSelectedPeople} onPreview={regId => setViewAs(`reg:${regId}`)} />
                <button type="button" disabled={selectedPeople.length === 0 || singleMut.isPending}
                  onClick={async () => { if (await confirm(t('admin.infomailEditor.singleConfirm', { count: selectedPeople.length }))) singleMut.mutate(selectedPeople) }}
                  className={primaryBtn}>
                  {t('admin.infomailEditor.singleSend', { count: selectedPeople.length })}
                </button>
              </div>
            )}
            {sendMsg && <p className={`text-[13px] mt-3 mb-0 ${sendMsg.ok ? 'text-fg-success' : 'text-fg-danger-strong'}`}>{sendMsg.text}</p>}
          </section>
        </div>

        {/* Vorschau */}
        <aside className={`${card} lg:sticky lg:top-4 flex flex-col gap-3`}>
          <div className="flex items-center gap-2">
            <h2 className="m-0 text-[15px] font-semibold flex-1">{t('admin.infomailEditor.preview')}</h2>
          </div>
          <div>
            <label className="block text-[12px] text-fg-soft mb-1">{t('admin.infomailEditor.viewAs')}</label>
            <select value={viewAs} onChange={e => setViewAs(e.target.value)} className={input}>
              <optgroup label={t('admin.infomailEditor.sampleData')}>
                {audience.length === 0 && <option value="sample:">{t('admin.infomailEditor.sampleNoType')}</option>}
                {previewTypes.map(tt => <option key={tt} value={`sample:${tt}`}>{tt}</option>)}
              </optgroup>
              {recipients && recipients.recipients.length + recipients.others.length > 0 && (
                <optgroup label={t('admin.infomailEditor.realParticipants')}>
                  {[...recipients.recipients, ...recipients.others].map(r => <option key={r.id} value={`reg:${r.id}`}>{r.name}{r.ticketType ? ` — ${r.ticketType}` : ''}</option>)}
                </optgroup>
              )}
            </select>
            {!eventSlug && canSeeParticipants && <p className="text-[11px] text-fg-subtle mt-1 mb-0">{t('admin.infomailEditor.realParticipantsHint')}</p>}
          </div>
          {!previewIsRecipient && (
            <p className="text-[12px] text-fg-warning-bright bg-ac-warning-bg-strong border border-ac-warning-line rounded px-3 py-2 m-0">{t('admin.infomailEditor.notRecipient')}</p>
          )}
          <iframe title={t('admin.infomailEditor.preview')} srcDoc={previewHtml} sandbox=""
            className="w-full h-[70vh] border border-ac-line-soft rounded bg-ac-inverse" />
        </aside>
      </div>

      {libraryOpen && (
        <LibraryModal templateId={id} onClose={() => setLibraryOpen(false)}
          onPick={b => {
            // Als Verweis einfügen (gleiche Id); steckt der Block schon in dieser Infomail, wird es eine eigene Kopie
            const already = blocks.some(x => x.id === b.id)
            addBlock({ id: already ? undefined : b.id, title: b.title, html: b.html, usedIn: already ? [] : [b.source] })
            setLibraryOpen(false)
          }} />
      )}
    </div>
  )
}
