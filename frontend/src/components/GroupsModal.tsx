import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import { useIsMobile } from '../hooks/useIsMobile'
import { CampGroupsSection } from './CampGroupsSection'
import { GroupScheme, GROUP_COLOR_PRESETS, groupColor, groupInitials, presetLabel } from '../utils/groupColors'

interface Props {
  slug: string
  groups: string[]
  overrides: Record<string, GroupScheme>
  onChange: (g: string, scheme: GroupScheme | null) => void
  onClose: () => void
}

export function GroupsModal({ slug, groups, overrides, onChange, onClose }: Props) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const isMobile = useIsMobile()
  const [importResult, setImportResult] = useState<string | null>(null)

  const importMut = useMutation({
    mutationFn: (overwrite: boolean) =>
      apiClient.post<{ updated: number }>(`/events/${slug}/camp-groups/import-groups`, { overwrite }),
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['distribution', slug] })
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
      qc.invalidateQueries({ queryKey: ['camp-groups', slug] })
      setImportResult(t('admin.groupsModal.importResult', { count: res.data.updated }))
    },
  })

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.75)', zIndex: 1000, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: isMobile ? '0.75rem' : 0 }}>
      <div style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 12, padding: isMobile ? 18 : 28, width: 820, maxWidth: '100%', maxHeight: isMobile ? '90dvh' : '85vh', display: 'flex', flexDirection: 'column', gap: 16 }}>

        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
          <h2 style={{ margin: 0, fontSize: 17, color: 'var(--acf-eeeeee,#eeeeee)' }}>{t('admin.groupsModal.title')}</h2>
          <button onClick={onClose} style={{ background: 'none', border: 0, color: 'var(--acf-666666,#666666)', fontSize: 22, lineHeight: 1, cursor: 'pointer', padding: isMobile ? '4px 8px' : '0 2px', marginRight: isMobile ? -8 : 0 }} title={t('admin.groupsModal.close')}>×</button>
        </div>

        <div style={{ overflowY: 'auto', flex: 1, display: 'flex', flexDirection: 'column', gap: 16 }}>
        <CampGroupsSection slug={slug} />

        {/* Import section */}
        <div style={{ padding: 12, background: 'var(--ac-111111,#111111)', borderRadius: 8, border: '1px solid var(--ac-2a2a2a,#2a2a2a)', display: 'flex', flexDirection: 'column', gap: 8 }}>
          <p style={{ margin: 0, fontSize: 12, color: 'var(--acf-666666,#666666)' }}>{t('admin.groupsModal.importHint')}</p>
          {importResult && (
            <p style={{ margin: 0, fontSize: 12, color: 'var(--acf-6abb6a,#6abb6a)' }}>{importResult}</p>
          )}
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <button
              onClick={() => { setImportResult(null); importMut.mutate(false) }}
              disabled={importMut.isPending}
              style={{ padding: '6px 12px', background: '#4466ff', border: 0, borderRadius: 7, color: '#fff', cursor: 'pointer', fontSize: 13, opacity: importMut.isPending ? 0.6 : 1 }}>
              {t('admin.groupsModal.fillEmptyOnly')}
            </button>
            <button
              onClick={() => { setImportResult(null); importMut.mutate(true) }}
              disabled={importMut.isPending}
              style={{ padding: '6px 12px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-555555,#555555)', borderRadius: 7, color: 'var(--acf-cc8844,#cc8844)', cursor: 'pointer', fontSize: 13, opacity: importMut.isPending ? 0.6 : 1 }}>
              {t('admin.groupsModal.overwriteAll')}
            </button>
          </div>
        </div>

        {/* Color management */}
        <details style={{ padding: 12, background: 'var(--ac-111111,#111111)', borderRadius: 8, border: '1px solid var(--ac-2a2a2a,#2a2a2a)' }}>
          <summary style={{ cursor: 'pointer', fontSize: 13, color: 'var(--acf-cccccc,#cccccc)' }}>{t('admin.groupsModal.ownColors')}</summary>
          <p style={{ margin: '8px 0 12px', fontSize: 12, color: 'var(--acf-888888,#888888)' }}>{t('admin.groupsModal.ownColorsHint')}</p>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
          {groups.length === 0 && (
            <p style={{ color: 'var(--acf-555555,#555555)', fontSize: 13 }}>{t('admin.groupsModal.noGroupsYet')}</p>
          )}
          {groups.map(g => {
            const current = overrides[g] ?? { bg: groupColor(g), text: '#fff' }
            const isOverridden = !!overrides[g]
            return (
              <div key={g} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                  <div style={{
                    width: 32, height: 32, borderRadius: 7, flexShrink: 0,
                    background: current.bg,
                    display: 'flex', alignItems: 'center', justifyContent: 'center',
                    color: current.text, fontSize: 11, fontWeight: 700,
                  }}>
                    {groupInitials(g)}
                  </div>
                  <span style={{ fontSize: 13, color: 'var(--acf-cccccc,#cccccc)', flex: 1, minWidth: 0, overflowWrap: 'anywhere' }}>{g}</span>
                  {isOverridden && (
                    <button
                      onClick={() => onChange(g, null)}
                      style={{ fontSize: 11, color: 'var(--acf-555555,#555555)', background: 'none', border: 0, cursor: 'pointer', padding: '2px 6px' }}
                      title={t('admin.groupsModal.resetToAuto')}>
                      {t('admin.groupsModal.resetToAutoShort')}
                    </button>
                  )}
                </div>
                {/* Handy: Farbfelder ohne Einzug und etwas größer zum Antippen */}
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: isMobile ? 7 : 5, paddingLeft: isMobile ? 0 : 42 }}>
                  {GROUP_COLOR_PRESETS.map(preset => {
                    const isActive = current.bg === preset.bg && current.text === preset.text
                    return (
                      <button
                        key={preset.id}
                        onClick={() => onChange(g, { bg: preset.bg, text: preset.text })}
                        title={presetLabel(preset, t)}
                        style={{
                          width: isMobile ? 32 : 26, height: isMobile ? 32 : 26, borderRadius: 6,
                          background: preset.bg,
                          border: isActive ? '2px solid var(--ac-ffffff,#ffffff)' : '2px solid transparent',
                          cursor: 'pointer', padding: 0,
                          boxShadow: isActive ? `0 0 0 2px ${preset.bg}` : 'none',
                          outline: isActive ? '2px solid var(--ac-ffffff,#ffffff)' : 'none',
                          transition: 'outline 0.1s',
                          flexShrink: 0,
                        }}
                      />
                    )
                  })}
                </div>
              </div>
            )
          })}
          </div>
        </details>
        </div>

        <button onClick={onClose}
          style={{ alignSelf: 'flex-end', padding: isMobile ? '9px 22px' : '6px 20px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 8, color: 'var(--acf-aaaaaa,#aaaaaa)', cursor: 'pointer' }}>
          {t('admin.groupsModal.close')}
        </button>
      </div>
    </div>
  )
}
