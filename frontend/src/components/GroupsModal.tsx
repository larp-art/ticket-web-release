import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import { useIsMobile } from '../hooks/useIsMobile'
import { CampGroupsSection } from './CampGroupsSection'
import Modal, { modalButtonClass } from './ui/Modal'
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
    // Klick daneben schließt nicht (wie bisher): Farbwahl und Gruppenpflege sollen nicht versehentlich enden
    <Modal title={t('admin.groupsModal.title')} onClose={onClose} size="lg" closeOnBackdrop={false} closeOnEscape={false}
      footer={<button type="button" onClick={onClose} className={modalButtonClass('secondary')}>{t('admin.groupsModal.close')}</button>}>
      <div className="flex flex-col gap-[16px]">
        <CampGroupsSection slug={slug} />

        {/* Import section */}
        <div className="p-[12px] bg-ac-sunken rounded-[8px] border border-ac-line-soft flex flex-col gap-[8px]">
          <p className="m-0 text-[12px] text-fg-subtle">{t('admin.groupsModal.importHint')}</p>
          {importResult && (
            <p className="m-0 text-[12px] text-fg-success">{importResult}</p>
          )}
          <div className="flex gap-[8px] flex-wrap">
            <button
              onClick={() => { setImportResult(null); importMut.mutate(false) }}
              disabled={importMut.isPending}
              className="py-[6px] px-[12px] bg-[#4466ff] border-0 rounded-[7px] text-white cursor-pointer text-[13px]" style={{ opacity: importMut.isPending ? 0.6 : 1 }}>
              {t('admin.groupsModal.fillEmptyOnly')}
            </button>
            <button
              onClick={() => { setImportResult(null); importMut.mutate(true) }}
              disabled={importMut.isPending}
              className="py-[6px] px-[12px] bg-ac-line-soft border border-ac-fill-dim rounded-[7px] text-fg-caution cursor-pointer text-[13px]" style={{ opacity: importMut.isPending ? 0.6 : 1 }}>
              {t('admin.groupsModal.overwriteAll')}
            </button>
          </div>
        </div>

        {/* Color management */}
        <details className="p-[12px] bg-ac-sunken rounded-[8px] border border-ac-line-soft">
          <summary className="cursor-pointer text-[13px] text-fg-normal">{t('admin.groupsModal.ownColors')}</summary>
          <p className="mt-[8px] mx-0 mb-[12px] text-[12px] text-fg-muted">{t('admin.groupsModal.ownColorsHint')}</p>
          <div className="flex flex-col gap-[14px]">
          {groups.length === 0 && (
            <p className="text-fg-faint text-[13px]">{t('admin.groupsModal.noGroupsYet')}</p>
          )}
          {groups.map(g => {
            const current = overrides[g] ?? { bg: groupColor(g), text: '#fff' }
            const isOverridden = !!overrides[g]
            return (
              <div key={g} className="flex flex-col gap-[6px]">
                <div className="flex items-center gap-[10px]">
                  <div className="w-[32px] h-[32px] rounded-[7px] shrink-0 flex items-center justify-center text-[11px] font-bold" style={{ background: current.bg, color: current.text }}>
                    {groupInitials(g)}
                  </div>
                  <span className="text-[13px] text-fg-normal flex-1 min-w-0 wrap-anywhere">{g}</span>
                  {isOverridden && (
                    <button
                      onClick={() => onChange(g, null)}
                      className="text-[11px] text-fg-faint [background:none] border-0 cursor-pointer py-[2px] px-[6px]"
                      title={t('admin.groupsModal.resetToAuto')}>
                      {t('admin.groupsModal.resetToAutoShort')}
                    </button>
                  )}
                </div>
                {/* Handy: Farbfelder ohne Einzug und etwas größer zum Antippen */}
                <div className="flex flex-wrap" style={{ gap: isMobile ? 7 : 5, paddingLeft: isMobile ? 0 : 42 }}>
                  {GROUP_COLOR_PRESETS.map(preset => {
                    const isActive = current.bg === preset.bg && current.text === preset.text
                    return (
                      <button
                        key={preset.id}
                        onClick={() => onChange(g, { bg: preset.bg, text: preset.text })}
                        title={presetLabel(preset, t)}
                        className="rounded-[6px] cursor-pointer p-0 [transition:outline_0.1s]! shrink-0" style={{ width: isMobile ? 32 : 26, height: isMobile ? 32 : 26, background: preset.bg, border: isActive ? '2px solid var(--ac-inverse)' : '2px solid transparent', boxShadow: isActive ? `0 0 0 2px ${preset.bg}` : 'none', outline: isActive ? '2px solid var(--ac-inverse)' : 'none' }}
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
    </Modal>
  )
}
