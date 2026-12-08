import { useState } from 'react'
import { useQuery, useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import { Modal, PullIssues, type PullIssue } from './LocationHubDialogs'
import { uiLocale } from '../../utils/format'

/** Erweiterte Fassung einer eigenen, gepushten Location beim Hub: Jemand hat dort eine Kopie angelegt und ergänzt. */
export interface HubVariant {
  recordId: string; version: number; updatedAt?: string | null; source?: string | null; author?: string | null
  /** Neu oder seit dem letzten Mal geändert. */
  isNew: boolean
  /** Schon als zusätzliche Location geladen. */
  copyLocationId?: string | null
  /** Beim Hub die aktuelle Version der Location (zuletzt geändert, nicht historisiert). */
  current?: boolean
  /** Vom Urheber einer anderen Version untergeordnet (historisiert): nur noch zum Nachlesen. */
  historizedInto?: string | null
}
interface Difference { field: string; hub?: string | null; local?: string | null }
interface VariantPlan {
  recordId: string; name: string; source?: string | null; author?: string | null; updatedAt?: string | null; version: number
  eventProtected: boolean; differences: Difference[]
}
interface ApplyResult { locationId: string; taken: string[]; issues: PullIssue[] }

const btnCls = "px-4 py-2 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-50"
const ghostCls = "px-4 py-2 bg-[color:var(--ac-2a2a2a,#2a2a2a)] border border-[color:var(--ac-444444,#444444)] rounded text-sm text-[color:var(--acf-cccccc,#cccccc)] cursor-pointer disabled:opacity-50"
const dangerCls = "px-4 py-2 bg-[color:var(--ac-2a0a0a,#2a0a0a)] border border-[color:var(--ac-6a1a1a,#6a1a1a)] rounded text-[color:var(--acf-ff8888,#ff8888)] text-sm font-semibold cursor-pointer disabled:opacity-50"
const smallCls = "px-3 py-1 bg-[color:var(--ac-2a2a3a,#2a2a3a)] border border-[color:var(--ac-444466,#444466)] rounded text-[color:var(--acf-ddddee,#ddddee)] text-xs font-semibold cursor-pointer disabled:opacity-50"

/** Wer die Fassung angelegt hat, für Überschriften und Hinweise. */
export function variantBy(v: { source?: string | null; author?: string | null }, fallback: string) {
  return v.source || v.author || fallback
}

/**
 * Vergleich der eigenen Location mit einer erweiterten Fassung vom Hub. Die Orga übernimmt einzelne Felder (Keine, Auswahl, Alle),
 * überschreibt die eigene Location vollständig oder lädt die Fassung als zusätzliche Location.
 */
export function VariantDialog({ locationId, hubId, hubName, variant, onChanged, onCopied, onClose }: {
  locationId: string; hubId: string; hubName: string; variant: HubVariant
  /** Eigene Location wurde geändert (Felder übernommen). */
  onChanged: () => void
  /** Die Fassung liegt jetzt als zusätzliche Location vor. */
  onCopied: (locationId: string) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const base = `/locations/${locationId}/hubs/${hubId}/variants/${variant.recordId}`
  const [choices, setChoices] = useState<Record<string, 'hub' | 'local'>>({})
  const [confirmAll, setConfirmAll] = useState(false)

  const { data: plan, error, isLoading } = useQuery({
    queryKey: ['location-variant-plan', locationId, hubId, variant.recordId, variant.version],
    queryFn: () => apiClient.post<VariantPlan>(`${base}/plan`).then(r => r.data),
    gcTime: 0,
  })
  const apply = useMutation({
    mutationFn: (all: boolean) => apiClient.post<ApplyResult>(`${base}/apply`, all ? { all: true } : { choices }).then(r => r.data),
    onSuccess: r => { if (r.issues.length === 0) { onChanged(); onClose() } },
  })
  const copy = useMutation({
    mutationFn: () => apiClient.post<{ locationId: string; created: boolean; issues: PullIssue[] }>(`${base}/copy`).then(r => r.data),
    onSuccess: r => { if (r.issues.length === 0) onCopied(r.locationId) },
  })

  const by = variantBy(plan ?? variant, hubName)
  const label = (f: string) => t(`admin.locationPull.fields.${f}`)
  const date = (s?: string | null) => s ? new Date(s).toLocaleDateString(uiLocale(), { dateStyle: 'medium' }) : ''
  const diffs = plan?.differences ?? []
  const picked = diffs.filter(d => choices[d.field] === 'hub').length
  const setAll = (side: 'hub' | 'local') => setChoices(Object.fromEntries(diffs.map(d => [d.field, side])))
  const busy = apply.isPending || copy.isPending

  // Nicht alles geladen: zeigen, was fehlt
  const issues = apply.data?.issues.length ? apply.data.issues : copy.data?.issues.length ? copy.data.issues : null
  if (issues) {
    const done = () => { if (copy.data) onCopied(copy.data.locationId); else { onChanged(); onClose() } }
    return (
      <Modal title={t('admin.locationPull.incompleteTitle')} onClose={done} wide testId="variant-incomplete">
        <div className="overflow-y-auto flex flex-col gap-3">
          <PullIssues issues={issues} />
          <p className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)] m-0">{t('admin.locationVariants.incompleteHint', { hub: hubName })}</p>
        </div>
        <div className="flex gap-3 flex-wrap justify-end border-t border-[color:var(--ac-222222,#222222)] pt-3">
          <button className={btnCls} onClick={done}>{t('admin.locations.close')}</button>
        </div>
      </Modal>
    )
  }

  return (
    <Modal title={t('admin.locationVariants.dialogTitle', { by })} onClose={onClose} wide testId="variant">
      {isLoading && <p className="text-[color:var(--acf-888888,#888888)] text-sm m-0">{t('admin.locations.loading')}</p>}
      {error && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{errorText(error) ?? t('admin.locationVariants.failed')}</p>}
      {plan && (
        <div className="overflow-y-auto flex flex-col gap-3">
          <p className="text-sm text-[color:var(--acf-cccccc,#cccccc)] m-0">
            {t('admin.locationVariants.intro', { by, hub: hubName, date: date(plan.updatedAt) })}
          </p>
          {plan.eventProtected && <p className="text-[color:var(--acf-e0b040,#e0b040)] text-sm m-0" data-event-warning>⚠ {t('admin.locationVariants.eventWarning')}</p>}
          {diffs.length === 0 && <p className="text-[color:var(--acf-88ff88,#88ff88)] text-sm m-0" data-variant-same>{t('admin.locationVariants.same')}</p>}
          {diffs.length > 0 && (
            <>
              <div className="flex flex-wrap items-center gap-2">
                <span className="text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locationVariants.choose')}</span>
                <button className={smallCls} onClick={() => setAll('local')} data-variant-none>{t('admin.locationVariants.none')}</button>
                <button className={smallCls} onClick={() => setAll('hub')} data-variant-all>{t('admin.locationVariants.all')}</button>
              </div>
              {diffs.map(d => (
                <div key={d.field} className="bg-[color:var(--ac-111111,#111111)] border border-[color:var(--ac-2a2a2a,#2a2a2a)] rounded p-3" data-difference={d.field}>
                  <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0 mb-2 font-semibold uppercase tracking-wide">{label(d.field)}</p>
                  {(['local', 'hub'] as const).map(side => (
                    <label key={side} className="flex items-start gap-2 py-1 cursor-pointer">
                      <input type="radio" name={`v-${d.field}`} className="mt-[3px]" checked={(choices[d.field] ?? 'local') === side}
                        onChange={() => setChoices(x => ({ ...x, [d.field]: side }))} />
                      <span className="text-sm text-[color:var(--acf-dddddd,#dddddd)] min-w-0">
                        <span className="text-[color:var(--acf-888888,#888888)] text-xs block">{side === 'hub' ? t('admin.locationVariants.theirs', { by }) : t('admin.locationPull.here')}</span>
                        <span className="break-words">{(side === 'hub' ? d.hub : d.local) || <em className="text-[color:var(--acf-666666,#666666)]">{t('admin.locationPull.empty')}</em>}</span>
                      </span>
                    </label>
                  ))}
                </div>
              ))}
              <p className="text-xs text-[color:var(--acf-888888,#888888)] m-0">{t('admin.locationVariants.filesHint', { hub: hubName })}</p>
            </>
          )}
        </div>
      )}
      {(apply.isError || copy.isError) && (
        <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm m-0">{errorText(apply.error ?? copy.error) ?? t('admin.locationVariants.failed')}</p>
      )}
      {confirmAll ? (
        <div className="flex gap-3 flex-wrap justify-end items-center border-t border-[color:var(--ac-222222,#222222)] pt-3">
          <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm mr-auto">{t('admin.locationVariants.overwriteConfirm', { by })}</span>
          <button className={ghostCls} onClick={() => setConfirmAll(false)} disabled={busy}>{t('admin.locations.cancel')}</button>
          <button className={dangerCls} onClick={() => apply.mutate(true)} disabled={busy} data-variant-overwrite-yes>
            {apply.isPending ? t('admin.locationVariants.applying') : t('admin.locationVariants.overwriteYes')}
          </button>
        </div>
      ) : (
        <div className="flex gap-3 flex-wrap justify-end border-t border-[color:var(--ac-222222,#222222)] pt-3">
          <button className={ghostCls} onClick={onClose} disabled={busy}>{t('admin.locations.cancel')}</button>
          {plan && (
            <>
              <button className={ghostCls} onClick={() => copy.mutate()} disabled={busy} data-variant-copy>
                {copy.isPending ? t('admin.locationVariants.copying') : variant.copyLocationId ? t('admin.locationVariants.openCopy') : t('admin.locationVariants.loadCopy')}
              </button>
              <button className={dangerCls} onClick={() => setConfirmAll(true)} disabled={busy} data-variant-overwrite>{t('admin.locationVariants.overwriteAll')}</button>
              {diffs.length > 0 && (
                <button className={btnCls} onClick={() => apply.mutate(false)} disabled={busy || picked === 0} data-variant-apply>
                  {apply.isPending ? t('admin.locationVariants.applying') : t('admin.locationVariants.applySelection', { count: picked })}
                </button>
              )}
            </>
          )}
        </div>
      )}
    </Modal>
  )
}
