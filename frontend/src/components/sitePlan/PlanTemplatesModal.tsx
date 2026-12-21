import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useGlobalRoles } from '../../hooks/useEventAccess'
import { errorText as errorStyle, mutedText, panelBtn, panelInput, primaryBtn } from './planUi'
import { uiLocale } from '../../utils/format'
import type { ApiError } from '../../types'
import { errorText } from '../../utils/errorText'
import Modal from '../ui/Modal'
import { useDialogs } from '../ui/DialogProvider'

interface Template {
  id: string
  name: string
  locationName: string
  ownLocation: boolean
  hasImage: boolean
  count: number
  updatedAt: string
}

interface Props {
  slug: string
  positionId: string
  defaultName: string
  hasPlan: boolean
  hasShapes: boolean
  /** Speichert offene Änderungen, false = fehlgeschlagen */
  flush: () => Promise<boolean>
  revision: () => number
  onApplied: () => void
  onClose: () => void
}

// name: Vorlage gleichen Namens bei 409 mit code 'exists'
type TemplateError = ApiError<{ name?: string }>

/** Planvorlagen: Plan an der Location speichern oder eine Vorlage in dieses Areal laden. */
export function PlanTemplatesModal({ slug, positionId, defaultName, hasPlan, hasShapes, flush, revision, onApplied, onClose }: Props) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const canDelete = useGlobalRoles().some(r => ['Admin', 'Editor', 'EventManager'].includes(r))
  const [name, setName] = useState(defaultName)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const { data } = useQuery<{ hasLocation: boolean; templates: Template[] }>({
    queryKey: ['plan-templates', slug],
    queryFn: () => apiClient.get(`/events/${slug}/distribution/plan-templates`).then(r => r.data),
  })

  const run = useMutation({
    mutationFn: (action: () => Promise<string | null>) => action(),
    onMutate: () => { setMessage(null); setError(null) },
    onSuccess: msg => { if (msg) setMessage(msg); qc.invalidateQueries({ queryKey: ['plan-templates', slug] }) },
    onError: (err: TemplateError) => setError(err.response?.data?.code === 'changed'
      ? t('admin.sitePlan.conflict') : errorText(err) ?? t('admin.sitePlan.saveFailed')),
  })

  const ensureSaved = async () => { if (!await flush()) throw { response: { data: { error: t('admin.sitePlan.saveFirst') } } } satisfies TemplateError }

  const saveTemplate = () => run.mutate(async () => {
    await ensureSaved()
    const url = `/events/${slug}/distribution/positions/${positionId}/plan-templates`
    try {
      await apiClient.post(url, { name: name.trim() })
    } catch (err) {
      const res = (err as TemplateError).response
      if (res?.status !== 409 || res.data?.code !== 'exists') throw err
      if (!(await confirm({ message: t('admin.sitePlan.templateExists', { name: res.data.name }), danger: true }))) return null
      await apiClient.post(url, { name: name.trim(), replace: true })
    }
    return t('admin.sitePlan.templateSaved', { name: name.trim() })
  })

  const apply = async (tpl: Template) => {
    if (hasShapes && !(await confirm({ message: t('admin.sitePlan.applyConfirm', { name: tpl.name }), danger: true }))) return
    run.mutate(async () => {
      if (hasPlan) await ensureSaved()
      await apiClient.post(`/events/${slug}/distribution/positions/${positionId}/plan-templates/${tpl.id}/apply`, { revision: revision() })
      onApplied()
      return null
    })
  }

  return (
    <Modal title={t('admin.sitePlan.templates')} onClose={onClose} closeOnBackdrop={false} closeOnEscape={false}
      footer={<button onClick={onClose} style={panelBtn}>{t('admin.sitePlan.close')}</button>}>
      <div className="flex flex-col gap-[14px]">
        <p style={mutedText}>{t('admin.sitePlan.templatesIntro')}</p>

        {hasPlan && (data?.hasLocation ? (
          <div className="flex gap-[8px]">
            <input value={name} maxLength={120} aria-label={t('admin.sitePlan.templateName')} onChange={e => setName(e.target.value)} style={panelInput} />
            <button onClick={saveTemplate} disabled={!name.trim() || run.isPending} style={{ ...primaryBtn, whiteSpace: 'nowrap', opacity: name.trim() && !run.isPending ? 1 : 0.5 }}>
              {t('admin.sitePlan.saveAsTemplate')}
            </button>
          </div>
        ) : data && <p style={mutedText}>{t('admin.sitePlan.noLocation')}</p>)}
        {message && <p role="status" style={{ ...mutedText, color: 'var(--ac-fg-success)' }}>{message}</p>}
        {error && <p role="alert" style={errorStyle}>{error}</p>}

        <div className="flex flex-col gap-[6px]">
          {data?.templates.length === 0 && <p style={mutedText}>{t('admin.sitePlan.noTemplates')}</p>}
          {data?.templates.map(tpl => (
            <div key={tpl.id} data-template={tpl.name} className="flex items-center gap-[8px] py-[8px] px-[10px] bg-ac-sunken border border-ac-line-soft rounded-[8px]">
              <div className="flex-1 min-w-0">
                <div className="text-[14px] text-fg-strong wrap-anywhere">{tpl.name}</div>
                <div style={mutedText}>
                  {[tpl.locationName, t('admin.sitePlan.elements', { count: tpl.count }), tpl.hasImage ? t('admin.sitePlan.withImage') : null,
                    new Date(tpl.updatedAt).toLocaleDateString(uiLocale())].filter(Boolean).join(' · ')}
                </div>
              </div>
              <button onClick={() => apply(tpl)} disabled={run.isPending} style={panelBtn}>{t('admin.sitePlan.load')}</button>
              {canDelete && (
                <button disabled={run.isPending} aria-label={t('admin.sitePlan.deleteTemplate', { name: tpl.name })} title={t('admin.sitePlan.deleteTemplate', { name: tpl.name })}
                  onClick={async () => { if (await confirm({ message: t('admin.sitePlan.deleteTemplateConfirm', { name: tpl.name }), danger: true })) run.mutate(async () => { await apiClient.delete(`/events/${slug}/distribution/plan-templates/${tpl.id}`); return null }) }}
                  style={{ ...panelBtn, color: 'var(--ac-fg-danger-strong)' }}>×</button>
              )}
            </div>
          ))}
        </div>
      </div>
    </Modal>
  )
}
