import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { useDialogs } from '../../../components/ui/DialogProvider'
import type { EventRegistration } from '../../../types/registration'
import { useTickets } from './ticketsContext'
import { sel } from './constants'

type Preview = { html: string; templateName: string; ticketType: string }

/** Infosammlung-Vorschau einer Anmeldung, mit Versand an diese eine Person */
export function InfomailPreview({ reg }: { reg: EventRegistration }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { confirm } = useDialogs()
  const { slug, rights, infomailTemplates, previewTemplateId, setPreviewTemplateId } = useTickets()
  const [open, setOpen] = useState(false)
  const [preview, setPreview] = useState<Preview | null>(null)
  const [loading, setLoading] = useState(false)
  const [sendMsg, setSendMsg] = useState<{ ok: boolean; text: string } | null>(null)

  async function loadPreview(templateId: string) {
    if (!templateId) return
    setLoading(true)
    setPreview(null)
    try {
      const res = await apiClient.get<Preview>(`/events/${slug}/registrations/${reg.id}/infomail-preview`, { params: { templateId } })
      setPreview(res.data)
    } catch { /* ignore */ } finally {
      setLoading(false)
    }
  }

  // Infomail an eine einzelne Person (Versand nur Admin, wie der Broadcast)
  const sendToPerson = useMutation({
    mutationFn: ({ templateId, registrationId }: { templateId: string; registrationId: string }) =>
      apiClient.post<{ queued: number }>(`/events/${slug}/infomail-broadcast`, { templateId, sendToAll: false, registrationIds: [registrationId] }),
    onSuccess: res => {
      setSendMsg(res.data.queued > 0
        ? { ok: true, text: t('admin.eventTickets.sendToPersonDone') }
        : { ok: false, text: t('admin.eventTickets.sendToPersonEmpty') })
      qc.invalidateQueries({ queryKey: ['email-outbox-count'] })
    },
    onError: () => setSendMsg({ ok: false, text: t('admin.eventTickets.sendFailed') }),
  })

  return (
    <div className="mt-4 pt-4 border-t border-ac-line-soft">
      <div className="flex items-center gap-3 mb-3">
        <span className="text-[0.8rem] text-fg-muted uppercase tracking-wide">{t('admin.eventTickets.infoCollectionLabel')}</span>
        <button
          onClick={() => {
            if (open) {
              setOpen(false)
            } else {
              setOpen(true)
              setPreview(null)
              setSendMsg(null)
              if (previewTemplateId) void loadPreview(previewTemplateId)
            }
          }}
          className="text-[0.78rem] text-fg-info bg-transparent border border-ac-indigo-line rounded px-2 py-0.5 cursor-pointer">
          {open ? t('admin.eventTickets.close') : t('admin.eventTickets.show')}
        </button>
      </div>
      {open && (
        <div>
          <select
            value={previewTemplateId}
            onChange={e => {
              setPreviewTemplateId(e.target.value)
              setPreview(null)
              setSendMsg(null)
              if (e.target.value) void loadPreview(e.target.value)
            }}
            className={`${sel} w-full mb-3 text-[length:0.82rem]!`}>
            <option value="">{t('admin.eventTickets.chooseTemplatePlaceholder')}</option>
            {infomailTemplates.map(tpl => <option key={tpl.id} value={tpl.id}>{tpl.name}</option>)}
          </select>
          {loading && (
            <p className="text-[0.82rem] text-fg-subtle">{t('admin.common.loading')}</p>
          )}
          {preview && (
            <>
              <p className="text-[0.75rem] mb-2 text-fg-faint">
                {t('admin.eventTickets.ticketTypePrefix')} <span style={{ color: preview.ticketType ? 'var(--ac-fg-info)' : 'var(--ac-fg-danger)' }}>
                  {preview.ticketType || t('admin.eventTickets.ticketTypeNotDetected')}
                </span>
              </p>
              {/* Infomail-HTML stammt aus Vorlagen (auch von Rollen ohne Admin) — nur abgeschottet anzeigen */}
              <iframe sandbox="" title={preview.templateName}
                className="w-full border border-ac-line rounded bg-white h-[400px]"
                srcDoc={`<style>body{margin:12px;font:14px sans-serif;color:#111}</style>${preview.html}`} />
              {rights.canSendInfomail && (
                <div className="flex items-center gap-3 mt-2">
                  <button
                    disabled={sendToPerson.isPending}
                    onClick={async () => {
                      if (await confirm(t('admin.eventTickets.confirmSendToPerson', { name: `${reg.firstName} ${reg.lastName}` })))
                        sendToPerson.mutate({ templateId: previewTemplateId, registrationId: reg.id })
                    }}
                    className="text-[0.82rem] text-fg-info bg-transparent border border-ac-indigo-line rounded px-3 py-1 cursor-pointer">
                    {t('admin.eventTickets.sendToPerson')}
                  </button>
                  {sendMsg && <span className={`text-[0.78rem] ${sendMsg.ok ? 'text-fg-success' : 'text-fg-danger'}`}>{sendMsg.text}</span>}
                </div>
              )}
            </>
          )}
        </div>
      )}
    </div>
  )
}
