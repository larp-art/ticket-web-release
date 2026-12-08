import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { EventRight, useEventAccess } from '../../hooks/useEventAccess'
import { errorText } from '../../utils/errorText'
import { eventDate } from '../../utils/eventDate'
import InfomailPersonPicker, { type InfomailRecipients } from '../../components/admin/InfomailPersonPicker'
import { uiLocale } from '../../utils/format'

interface TemplateSummary { id: string; name: string; assignedTicketTypes: string | null }
interface AdminEvent { id: string; slug: string; title: string; startDate: string }
interface Preview { html: string; subject: string }

const card = 'bg-[color:var(--ac-161616,#161616)] border border-[color:var(--ac-2c2c2c,#2c2c2c)] rounded-lg p-4 md:p-5'
const label = 'block text-[12px] text-[color:var(--acf-aaaaaa,#aaaaaa)] mb-1'
const hint = 'text-[13px] text-[color:var(--acf-888888,#888888)] m-0'
const input = 'w-full px-3 py-2 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border'
const smallBtn = 'px-3 py-[5px] max-md:py-2 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded-[5px] text-[color:var(--acf-dddddd,#dddddd)] text-[13px] cursor-pointer font-inherit disabled:opacity-50 disabled:cursor-default'
const primaryBtn = 'px-4 py-2 bg-[#2f6f3f] border-0 rounded-[6px] text-white text-[13px] font-semibold cursor-pointer font-inherit disabled:opacity-50 disabled:cursor-default'
const errorCls = 'text-[13px] text-[color:var(--acf-ff6666,#ff6666)] m-0'

/**
 * Infomails für Personen mit dem Recht "Infomails" nur in einzelnen Veranstaltungen (Freigabeliste): vorhandene Vorlagen ansehen und
 * an Teilnehmende dieser Veranstaltungen verschicken. Bearbeiten geht nur mit dem Recht aus der Rollen-Matrix (InfomailsPage).
 */
export default function InfomailSendPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const access = useEventAccess()
  const [chosenSlug, setChosenSlug] = useState('')
  const [templateId, setTemplateId] = useState('')
  const [selected, setSelected] = useState<string[]>([])
  const [previewId, setPreviewId] = useState<string | null>(null)
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null)

  const { data: allEvents, error: eventsError } = useQuery<AdminEvent[]>({
    queryKey: ['admin-events-for-infomail'],
    queryFn: () => apiClient.get('/admin/events').then(r => r.data),
  })
  const { data: templates, error: templatesError } = useQuery<TemplateSummary[]>({
    queryKey: ['infomail-templates'],
    queryFn: () => apiClient.get('/infomails/templates').then(r => r.data),
  })
  const events = (allEvents ?? []).filter(e => access.has(e.id, EventRight.Infomails))
    .sort((a, b) => b.startDate.localeCompare(a.startDate))
  // Nur eine Veranstaltung: gleich gewählt. Eine inzwischen entzogene zählt nicht mehr.
  const slug = events.some(e => e.slug === chosenSlug) ? chosenSlug : events.length === 1 ? events[0].slug : ''
  const ready = !!slug && !!templateId

  const { data: recipients, error: recipientsError } = useQuery<InfomailRecipients>({
    queryKey: ['infomail-recipients', templateId, slug, 'send'],
    queryFn: () => apiClient.get(`/infomails/templates/${templateId}/recipients`, { params: { eventSlug: slug } }).then(r => r.data),
    enabled: ready,
  })
  const { data: preview, error: previewError, isFetching: previewLoading } = useQuery<Preview>({
    queryKey: ['infomail-send-preview', slug, previewId, templateId],
    queryFn: () => apiClient.get(`/events/${slug}/registrations/${previewId}/infomail-preview`,
      { params: { templateId, ignoreAudience: true } }).then(r => r.data),
    enabled: ready && !!previewId,
    gcTime: 0,
  })

  // Andere Veranstaltung oder Infomail: Auswahl, Vorschau und Meldung gehören nicht mehr dazu
  useEffect(() => { setSelected([]); setPreviewId(null); setMessage(null) }, [slug, templateId])

  const send = useMutation({
    mutationFn: (request: { sendToAll: boolean; registrationIds?: string[] }) =>
      apiClient.post<{ queued: number; noContent: string[] }>(`/events/${slug}/infomail-broadcast`, { templateId, ...request }).then(r => r.data),
    onMutate: () => setMessage(null),
    onSuccess: ({ queued, noContent }) => {
      const parts = [
        ...(queued > 0 ? [t('admin.infomailEditor.queued', { count: queued })] : []),
        ...(noContent.length > 0 ? [t('admin.infomailEditor.singleNoContent', { names: noContent.join(', ') })] : []),
      ]
      setMessage({ ok: queued > 0 && noContent.length === 0, text: parts.join(' ') || t('admin.infomailEditor.sendFailed') })
      setSelected([])
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: err => setMessage({ ok: false, text: errorText(err) ?? t('admin.infomailEditor.sendFailed') }),
    // Auch nach einem Fehler: Vielleicht liegen schon einige Mails im Ausgang
    onSettled: () => qc.invalidateQueries({ queryKey: ['infomail-recipients', templateId] }),
  })

  const fresh = recipients ? recipients.total - recipients.alreadySent : 0
  const people = recipients ? [...recipients.recipients, ...recipients.others] : []
  const loadError = eventsError ?? templatesError ?? recipientsError

  return (
    <div className="max-w-[1400px] mx-auto w-full p-4 sm:px-6 sm:py-8" data-testid="infomail-send">
      <h1 className="m-0 mb-2">{t('admin.infomails.title')}</h1>
      <p className="text-[color:var(--acf-888888,#888888)] text-sm mb-6 max-w-[760px]">{t('admin.infomailSend.intro')}</p>
      {loadError && <p role="alert" className={`${errorCls} mb-4`}>{errorText(loadError) ?? t('admin.infomailSend.loadFailed')}</p>}

      <div className="grid gap-6 items-start grid-cols-1 lg:grid-cols-[minmax(0,1fr)_minmax(360px,460px)]">
        <section className={`${card} min-w-0`}>
          <label className={label} htmlFor="infomail-event">{t('admin.infomailEditor.event')}</label>
          <select id="infomail-event" value={slug} onChange={e => setChosenSlug(e.target.value)} disabled={send.isPending} className={`${input} mb-3`}>
            <option value="">{t('admin.infomailEditor.chooseEvent')}</option>
            {events.map(e => <option key={e.id} value={e.slug}>{e.title} ({eventDate(e.startDate).toLocaleDateString(uiLocale())})</option>)}
          </select>

          <label className={label} htmlFor="infomail-template">{t('admin.infomailSend.template')}</label>
          <select id="infomail-template" value={templateId} onChange={e => setTemplateId(e.target.value)} disabled={send.isPending} className={input}>
            <option value="">{t('admin.infomailSend.chooseTemplate')}</option>
            {(templates ?? []).map(tpl => <option key={tpl.id} value={tpl.id}>{tpl.name}</option>)}
          </select>
          {templates?.length === 0 && <p className={`${hint} mt-2`}>{t('admin.infomailSend.noTemplates')}</p>}

          {ready && recipients && (
            <>
              <p className="text-[13px] text-[color:var(--acf-cccccc,#cccccc)] mt-4 mb-3">
                {t('admin.infomailEditor.recipientCount', { count: recipients.total })}
                {recipients.alreadySent > 0 && <> {t('admin.infomailEditor.alreadySentCount', { count: recipients.alreadySent })}</>}
              </p>
              <div className="flex gap-2 flex-wrap">
                <button type="button" className={primaryBtn} disabled={fresh === 0 || send.isPending}
                  onClick={() => { if (confirm(t('admin.infomailEditor.confirmSendNew', { count: fresh }))) send.mutate({ sendToAll: false }) }}>
                  {fresh === 0 && recipients.total > 0 ? t('admin.infomailEditor.allReceived') : t('admin.infomailEditor.sendNew', { count: fresh })}
                </button>
                {recipients.alreadySent > 0 && (
                  <button type="button" className={smallBtn} disabled={send.isPending}
                    onClick={() => { if (confirm(t('admin.infomailEditor.confirmSendAll', { count: recipients.total }))) send.mutate({ sendToAll: true }) }}>
                    {t('admin.infomailEditor.sendAll', { count: recipients.total })}
                  </button>
                )}
              </div>

              <div className="mt-4 pt-4 border-t border-[color:var(--ac-2c2c2c,#2c2c2c)]">
                <h2 className="text-[13px] font-semibold text-[color:var(--acf-e8e8e8,#e8e8e8)] m-0 mb-1">{t('admin.infomailEditor.singleTitle')}</h2>
                <p className={`${hint} mb-2`}>{t('admin.infomailEditor.singleHint')}</p>
                <InfomailPersonPicker recipients={recipients} selected={selected} onChange={setSelected} onPreview={setPreviewId} />
                <button type="button" className={primaryBtn} disabled={selected.length === 0 || send.isPending}
                  onClick={() => { if (confirm(t('admin.infomailEditor.singleConfirm', { count: selected.length }))) send.mutate({ sendToAll: false, registrationIds: selected }) }}>
                  {t('admin.infomailEditor.singleSend', { count: selected.length })}
                </button>
              </div>
              <p className={`${hint} mt-4`}>{t('admin.infomailSend.outboxHint')}</p>
            </>
          )}
          {message && (
            <p role="status" data-testid="infomail-send-result" className={`text-[13px] mt-3 mb-0 ${message.ok ? 'text-[color:var(--acf-77cc77,#77cc77)]' : 'text-[color:var(--acf-ff6666,#ff6666)]'}`}>{message.text}</p>
          )}
        </section>

        <aside className={`${card} lg:sticky lg:top-4 flex flex-col gap-3 min-w-0`}>
          <h2 className="m-0 text-[15px] font-semibold">{t('admin.infomailEditor.preview')}</h2>
          {people.length > 0 && (
            <div>
              <label className={label} htmlFor="infomail-view-as">{t('admin.infomailEditor.viewAs')}</label>
              <select id="infomail-view-as" value={previewId ?? ''} onChange={e => setPreviewId(e.target.value || null)} className={input}>
                <option value="">{t('admin.infomailSend.choosePerson')}</option>
                {people.map(p => <option key={p.id} value={p.id}>{p.name}{p.ticketType ? ` — ${p.ticketType}` : ''}</option>)}
              </select>
            </div>
          )}
          {!previewId && <p className={hint}>{t('admin.infomailSend.previewHint')}</p>}
          {previewId && recipients?.others.some(p => p.id === previewId) && (
            <p className="text-[12px] text-[color:var(--acf-f0c060,#f0c060)] m-0">{t('admin.infomailEditor.notRecipient')}</p>
          )}
          {previewId && previewLoading && !preview && <p className={hint}>{t('admin.common.loading')}</p>}
          {previewError && <p role="alert" className={errorCls}>{errorText(previewError) ?? t('admin.infomailSend.loadFailed')}</p>}
          {previewId && preview && !previewError && (
            <>
              <p className="text-[13px] font-semibold m-0" style={{ overflowWrap: 'anywhere' }}>{preview.subject}</p>
              {/* Abgeschottet wie im Designer: kein Skript, kein Zugriff auf die Anmeldung */}
              <iframe title={t('admin.infomailEditor.preview')} sandbox="" srcDoc={`<style>body{margin:16px;font:15px Arial,sans-serif;color:#222}img{max-width:100%}</style>${preview.html}`}
                className="w-full h-[60vh] border border-[color:var(--ac-2c2c2c,#2c2c2c)] rounded bg-white" />
            </>
          )}
        </aside>
      </div>
    </div>
  )
}
