import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

export default function MaintenanceModeControl() {
  const { t } = useTranslation()
  const qc = useQueryClient()

  const [maintenanceMode, setMaintenanceMode] = useState<'off' | 'medium' | 'on'>('off')
  const { data: maintenanceData } = useQuery({
    queryKey: ['maintenance-mode'],
    queryFn: () => apiClient.get<{ mode: 'off' | 'medium' | 'on' }>('/settings/maintenance').then(r => r.data),
  })
  useEffect(() => { if (maintenanceData) setMaintenanceMode(maintenanceData.mode) }, [maintenanceData])

  const saveMaintenanceMutation = useMutation({
    mutationFn: (mode: 'off' | 'medium' | 'on') => apiClient.put('/settings/maintenance', { mode }),
    onSuccess: (_, mode) => {
      setMaintenanceMode(mode)
      qc.invalidateQueries({ queryKey: ['maintenance-mode'] })
    },
  })

  return (
    <section className="rounded-lg p-6 border mb-6" style={{ background: 'var(--at-surface)', borderColor: 'var(--at-border)' }}>
      <h2 className="text-[1.1rem] mb-[0.35rem] font-semibold" style={{ color: 'var(--at-text)' }}>{t('admin.settings.maintenanceTitle')}</h2>
      <p className="text-[0.85rem] mb-5" style={{ color: 'var(--at-muted)' }}>
        {t('admin.settings.maintenanceDesc')}
      </p>
      <div className="flex flex-col gap-1">
        {(['off', 'medium', 'on'] as const).map(mode => (
          <label key={mode}
            className="flex items-start gap-3 px-3 py-3 rounded border cursor-pointer"
            style={{ borderColor: 'var(--at-border)', background: 'var(--at-bg)' }}>
            <input type="radio" name="maintenanceMode" checked={maintenanceMode === mode}
              onChange={() => saveMaintenanceMutation.mutate(mode)}
              className="w-4 h-4 mt-[2px] cursor-pointer accent-red shrink-0" />
            <span>
              <span className="block text-sm font-semibold" style={{ color: 'var(--at-text)' }}>
                {t(`admin.settings.maintenance${mode.charAt(0).toUpperCase()}${mode.slice(1)}`)}
              </span>
              <span className="block text-[0.8rem] mt-[2px]" style={{ color: 'var(--at-muted)' }}>
                {t(`admin.settings.maintenance${mode.charAt(0).toUpperCase()}${mode.slice(1)}Desc`)}
              </span>
            </span>
          </label>
        ))}
      </div>
      {saveMaintenanceMutation.isSuccess && (
        <span className="inline-block mt-4" style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>
          ✓ {t('admin.settings.saved')}
        </span>
      )}
    </section>
  )
}
