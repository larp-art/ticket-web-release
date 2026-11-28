import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

/** Lizenzen wie im Backend (LocationFileRights.Licenses), SPDX-Kennungen. */
export const FILE_LICENSES = ['CC0-1.0', 'CC-BY-4.0', 'CC-BY-SA-4.0', 'CC-BY-NC-4.0', 'CC-BY-NC-SA-4.0', 'CC-BY-ND-4.0', 'LicenseRef-Permission'] as const

export interface FileRights { license?: string | null; author?: string | null; aiGenerated?: boolean }

export const shareable = (r: FileRights) => !!r.license && (!!r.author?.trim() || !!r.aiGenerated)

const smallInp = "px-2 py-1 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-xs"

/**
 * Lizenz, Urheber und KI-Kennzeichen einer Datei (Dokument oder Grundriss). Ohne Lizenz und Urheber (oder KI-Kennzeichen) geht die
 * Datei nicht an Location-Hubs; in der Instanz bleibt sie wie bisher nutzbar.
 */
export default function FileRightsEditor({ url, value, onSaved }: { url: string; value: FileRights; onSaved: () => void }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState({ license: value.license ?? '', author: value.author ?? '', aiGenerated: !!value.aiGenerated })
  const save = useMutation({
    mutationFn: () => apiClient.put(url, { license: form.license || null, author: form.author.trim() || null, aiGenerated: form.aiGenerated }),
    onSuccess: () => { setOpen(false); onSaved() },
  })
  const ok = shareable(value)
  const summary = ok
    ? [value.author ? `© ${value.author}` : null, t(`admin.fileRights.license.${value.license}`), value.aiGenerated ? t('admin.fileRights.ai') : null].filter(Boolean).join(' · ')
    : value.license ? t('admin.fileRights.authorMissing') : t('admin.fileRights.missing')

  return (
    <div className="text-xs w-full">
      <span className={ok ? 'text-[color:var(--acf-88cc88,#88cc88)]' : 'text-[color:var(--acf-c9a227,#c9a227)]'}>{ok ? '✓ ' : ''}{summary}</span>
      {!open && (
        <button type="button" onClick={() => { setForm({ license: value.license ?? '', author: value.author ?? '', aiGenerated: !!value.aiGenerated }); setOpen(true) }}
          className="ml-2 bg-transparent border-0 text-[color:var(--acf-8888ff,#8888ff)] cursor-pointer text-xs p-0">{t('admin.fileRights.edit')}</button>
      )}
      {open && (
        <div className="flex flex-wrap items-center gap-2 mt-2">
          <select value={form.license} onChange={e => setForm(f => ({ ...f, license: e.target.value }))} className={smallInp} aria-label={t('admin.fileRights.licenseLabel')}>
            <option value="">{t('admin.fileRights.noLicense')}</option>
            {FILE_LICENSES.map(l => <option key={l} value={l}>{t(`admin.fileRights.license.${l}`)}</option>)}
          </select>
          <input value={form.author} maxLength={200} onChange={e => setForm(f => ({ ...f, author: e.target.value }))}
            placeholder={t('admin.fileRights.authorPlaceholder')} className={`${smallInp} w-[180px]`} aria-label={t('admin.fileRights.authorLabel')} />
          <label className="flex items-center gap-1 cursor-pointer text-[color:var(--acf-cccccc,#cccccc)]">
            <input type="checkbox" checked={form.aiGenerated} onChange={e => setForm(f => ({ ...f, aiGenerated: e.target.checked }))} />
            {t('admin.fileRights.aiLabel')}
          </label>
          <button type="button" onClick={() => save.mutate()} disabled={save.isPending}
            className="px-3 py-1 bg-[#4466ff] text-white border-0 rounded text-xs font-semibold cursor-pointer disabled:opacity-50">{t('admin.locations.save')}</button>
          <button type="button" onClick={() => setOpen(false)}
            className="px-3 py-1 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] text-xs cursor-pointer">{t('admin.locations.cancel')}</button>
          {save.isError && <span className="text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.locationHubs.actionFailed')}</span>}
          <p className="basis-full text-[color:var(--acf-888888,#888888)] m-0">{t('admin.fileRights.hint')}</p>
        </div>
      )}
    </div>
  )
}
