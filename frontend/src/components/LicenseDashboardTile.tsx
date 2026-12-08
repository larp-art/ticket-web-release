import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { useLicenseDetails, type LicenseDetails } from '../hooks/useLicenseStatus'
import { formatDateTime } from '../utils/format'

// Große Kachel oben im Admin-Dashboard (nur Admins), sobald mit der Lizenz etwas nicht stimmt: rot = nicht lizenziert
// (Besucher sehen den Hinweis), gelb = Lizenzserver zuletzt nicht erreichbar (Besucher sehen noch nichts, ab Ablauf schon).
export default function LicenseDashboardTile() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useLicenseDetails()
  const check = useMutation({
    mutationFn: () => apiClient.post<LicenseDetails>('/licensing/check').then(r => r.data),
    onSuccess: d => {
      qc.setQueryData(['license-details'], d)
      qc.invalidateQueries({ queryKey: ['license-status'] })
    },
  })
  if (!data || data.state === 'licensed') return null

  const red = data.state === 'notLicensed'
  const accent = red ? '#c62828' : '#d99a1c'
  const fmt = (iso: string | null) => (iso ? formatDateTime(iso) : '—')
  const reasonKey = !data.keyConfigured ? 'noKey' : data.reason ?? 'unknown'

  return (
    <section data-license-tile className="mb-6 rounded-xl p-5"
      style={{ background: `color-mix(in srgb, ${accent} 14%, var(--color-surface))`, border: `2px solid color-mix(in srgb, ${accent} 65%, var(--color-border))`, color: 'var(--color-content)' }}>
      <h2 className="text-[1.15rem] font-semibold mb-2" style={{ color: accent }}>
        {red ? t('license.tile.notLicensedTitle') : t('license.tile.checkFailingTitle')}
      </h2>
      <p className="text-[0.9rem] mb-3">
        {red
          ? t('license.tile.notLicensedText')
          : t('license.tile.checkFailingText', { since: fmt(data.lastFailedCheck), until: fmt(data.validUntil) })}
      </p>
      <dl className="grid gap-x-4 gap-y-1 text-[0.82rem] mb-4" style={{ gridTemplateColumns: 'max-content 1fr' }}>
        {red && <><dt style={{ opacity: 0.75 }}>{t('license.tile.reason')}</dt>
          <dd>{t(`license.reasons.${reasonKey}`, { defaultValue: data.reason ?? '' })}</dd></>}
        <dt style={{ opacity: 0.75 }}>{t('license.tile.validUntil')}</dt><dd>{fmt(data.validUntil)}</dd>
        <dt style={{ opacity: 0.75 }}>{t('license.tile.lastSuccess')}</dt><dd>{fmt(data.lastSuccessfulCheck)}</dd>
        <dt style={{ opacity: 0.75 }}>{t('license.tile.lastFailure')}</dt><dd>{fmt(data.lastFailedCheck)}</dd>
        <dt style={{ opacity: 0.75 }}>{t('license.tile.domain')}</dt><dd>{data.domain || '—'}</dd>
        <dt style={{ opacity: 0.75 }}>{t('license.tile.servers')}</dt><dd>{data.servers.join(', ')}</dd>
      </dl>
      <p className="text-[0.82rem] mb-4" style={{ opacity: 0.85 }}>
        {!data.keyConfigured ? t('license.tile.todoNoKey') : red ? t('license.tile.todoInvalid') : t('license.tile.todoUnreachable')}
      </p>
      <div className="flex flex-wrap items-center gap-3">
        {data.keyConfigured && (
          <button type="button" onClick={() => check.mutate()} disabled={check.isPending}
            className="px-4 py-2 rounded-lg text-sm font-medium cursor-pointer disabled:opacity-60"
            style={{ background: accent, color: '#fff', border: 'none' }}>
            {check.isPending ? t('license.tile.checking') : t('license.tile.checkNow')}
          </button>
        )}
        <Link to="/admin/settings/license" className="text-sm font-medium underline" style={{ color: accent }}>
          {t('license.tile.manage')}
        </Link>
      </div>
    </section>
  )
}
