import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useGlobalRoles } from '../../hooks/useEventAccess'
import { errorText, mutedText, panelBtn, panelInput, primaryBtn } from './planUi'
import { uiLocale } from '../../utils/format'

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

type ApiError = { response?: { status?: number; data?: { code?: string; error?: string; name?: string } } }

/** Planvorlagen: Plan an der Location speichern oder eine Vorlage in dieses Areal laden. */
export function PlanTemplatesModal({ slug, positionId, defaultName, hasPlan, hasShapes, flush, revision, onApplied, onClose }: Props) {
  const { t } = useTranslation()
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
    onError: (err: ApiError) => setError(err.response?.data?.code === 'changed'
      ? t('admin.sitePlan.conflict') : err.response?.data?.error ?? t('admin.sitePlan.saveFailed')),
  })

  const ensureSaved = async () => { if (!await flush()) throw { response: { data: { error: t('admin.sitePlan.saveFirst') } } } satisfies ApiError }

  const saveTemplate = () => run.mutate(async () => {
    await ensureSaved()
    const url = `/events/${slug}/distribution/positions/${positionId}/plan-templates`
    try {
      await apiClient.post(url, { name: name.trim() })
    } catch (err) {
      const res = (err as ApiError).response
      if (res?.status !== 409 || res.data?.code !== 'exists') throw err
      if (!confirm(t('admin.sitePlan.templateExists', { name: res.data.name }))) return null
      await apiClient.post(url, { name: name.trim(), replace: true })
    }
    return t('admin.sitePlan.templateSaved', { name: name.trim() })
  })

  const apply = (tpl: Template) => {
    if (hasShapes && !confirm(t('admin.sitePlan.applyConfirm', { name: tpl.name }))) return
    run.mutate(async () => {
      if (hasPlan) await ensureSaved()
      await apiClient.post(`/events/${slug}/distribution/positions/${positionId}/plan-templates/${tpl.id}/apply`, { revision: revision() })
      onApplied()
      return null
    })
  }

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)', zIndex: 1000, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: 12 }}>
      <div role="dialog" aria-label={t('admin.sitePlan.templates')} style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 12, padding: 24, width: 560, maxWidth: '100%', maxHeight: '85vh', display: 'flex', flexDirection: 'column', gap: 14 }}>
        <h2 style={{ margin: 0, fontSize: 17, color: 'var(--acf-eeeeee,#eeeeee)' }}>{t('admin.sitePlan.templates')}</h2>
        <p style={mutedText}>{t('admin.sitePlan.templatesIntro')}</p>

        {hasPlan && (data?.hasLocation ? (
          <div style={{ display: 'flex', gap: 8 }}>
            <input value={name} maxLength={120} aria-label={t('admin.sitePlan.templateName')} onChange={e => setName(e.target.value)} style={panelInput} />
            <button onClick={saveTemplate} disabled={!name.trim() || run.isPending} style={{ ...primaryBtn, whiteSpace: 'nowrap', opacity: name.trim() && !run.isPending ? 1 : 0.5 }}>
              {t('admin.sitePlan.saveAsTemplate')}
            </button>
          </div>
        ) : data && <p style={mutedText}>{t('admin.sitePlan.noLocation')}</p>)}
        {message && <p role="status" style={{ ...mutedText, color: 'var(--acf-6abb6a,#6abb6a)' }}>{message}</p>}
        {error && <p role="alert" style={errorText}>{error}</p>}

        <div style={{ overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: 6 }}>
          {data?.templates.length === 0 && <p style={mutedText}>{t('admin.sitePlan.noTemplates')}</p>}
          {data?.templates.map(tpl => (
            <div key={tpl.id} data-template={tpl.name} style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '8px 10px', background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 8 }}>
              <div style={{ flex: 1, minWidth: 0 }}>
                <div style={{ fontSize: 14, color: 'var(--acf-dddddd,#dddddd)', overflowWrap: 'anywhere' }}>{tpl.name}</div>
                <div style={mutedText}>
                  {[tpl.locationName, t('admin.sitePlan.elements', { count: tpl.count }), tpl.hasImage ? t('admin.sitePlan.withImage') : null,
                    new Date(tpl.updatedAt).toLocaleDateString(uiLocale())].filter(Boolean).join(' · ')}
                </div>
              </div>
              <button onClick={() => apply(tpl)} disabled={run.isPending} style={panelBtn}>{t('admin.sitePlan.load')}</button>
              {canDelete && (
                <button disabled={run.isPending} aria-label={t('admin.sitePlan.deleteTemplate', { name: tpl.name })} title={t('admin.sitePlan.deleteTemplate', { name: tpl.name })}
                  onClick={() => { if (confirm(t('admin.sitePlan.deleteTemplateConfirm', { name: tpl.name }))) run.mutate(async () => { await apiClient.delete(`/events/${slug}/distribution/plan-templates/${tpl.id}`); return null }) }}
                  style={{ ...panelBtn, color: 'var(--acf-ff6666,#ff6666)' }}>×</button>
              )}
            </div>
          ))}
        </div>
        <button onClick={onClose} style={{ ...panelBtn, alignSelf: 'flex-end' }}>{t('admin.sitePlan.close')}</button>
      </div>
    </div>
  )
}
