import { useEffect, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { apiClient } from '../../api/client'
import { compareText } from '../../utils/format'
import { useContentText } from '../../i18n/content'

// Wie TwoFactorService.EventAccessKey auf dem Server
const EVENT_ACCESS = '@EventAccess'

export default function SettingsUsersPage() {
  const { t } = useTranslation()
  useContentText() // neu zeichnen, sobald Übersetzungen eigener Rollennamen eintreffen
  const qc = useQueryClient()
  const { data: roles } = useQuery({
    queryKey: ['admin-role-names'],
    queryFn: () => apiClient.get<string[]>('/admin/roles').then(r => r.data),
  })
  const { data: settings } = useQuery({
    queryKey: ['settings-two-factor'],
    queryFn: () => apiClient.get<{ requiredRoles: string[] }>('/settings/two-factor').then(r => r.data),
  })
  const [required, setRequired] = useState<string[]>([])
  const [saved, setSaved] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState(false)

  useEffect(() => { if (settings) setRequired(settings.requiredRoles) }, [settings])

  const toggle = (role: string) =>
    setRequired(r => (r.includes(role) ? r.filter(x => x !== role) : [...r, role]))

  async function save() {
    setSaving(true)
    setError(false)
    try {
      const r = await apiClient.put<{ requiredRoles: string[] }>('/settings/two-factor', { requiredRoles: required })
      setRequired(r.data.requiredRoles)
      await qc.invalidateQueries({ queryKey: ['settings-two-factor'] })
      setSaved(true)
      setTimeout(() => setSaved(false), 3000)
    } catch {
      setError(true)
    } finally {
      setSaving(false)
    }
  }

  // EVENT_ACCESS ist keine Rolle, sondern steht für alle Konten mit einer persönlichen Freigabe
  const sortedRoles = [...(roles ?? []).sort((a, b) => compareText(roleLabel(a, t), roleLabel(b, t))), EVENT_ACCESS]

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.usersCategory')}</h1>

      <section className="bg-surface rounded-lg p-6 border border-border">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.twoFactorTitle')}</h2>
        <p className="text-sm text-muted mb-4">{t('admin.settings.twoFactorHint')}</p>
        <div className="flex gap-2 flex-wrap mb-5">
          {sortedRoles.map(role => {
            const on = required.includes(role)
            return (
              <button key={role} type="button" onClick={() => toggle(role)} aria-pressed={on}
                className={`min-h-9 px-3 py-1.5 rounded-full text-[0.85rem] cursor-pointer border ${on ? 'bg-[#4466ff] border-[#4466ff] text-white' : 'bg-[color:var(--ac-262626,#262626)] border-[color:var(--ac-3a3a3a,#3a3a3a)] text-[color:var(--acf-999999,#999999)]'}`}>
                {on && '✓ '}{role === EVENT_ACCESS ? t('admin.settings.twoFactorEventAccess') : roleLabel(role, t)}
              </button>
            )
          })}
        </div>
        <div className="flex items-center gap-3">
          <button type="button" onClick={save} disabled={saving}
            className="px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-[0.9rem] font-semibold cursor-pointer disabled:opacity-70">
            {t('admin.settings.twoFactorSave')}
          </button>
          {saved && <span className="text-[0.85rem]" style={{ color: 'var(--acf-3a9a3a,#3a9a3a)' }}>✓ {t('admin.settings.twoFactorSaved')}</span>}
          {error && <span className="text-[0.85rem] text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.settings.twoFactorSaveFailed')}</span>}
        </div>
      </section>
    </div>
  )
}
