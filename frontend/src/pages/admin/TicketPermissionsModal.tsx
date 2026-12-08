import { useState, useEffect } from 'react'
import { useQuery, useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { apiClient } from '../../api/client'
import { useContentText } from '../../i18n/content'

interface RolePermission {
  roleName: string
  description: string | null
  isBuiltIn: boolean
  permission: {
    canView: boolean
    canConfirm: boolean
    canManageApplications: boolean
    canMarkPaid: boolean
    canCancel: boolean
    canCheckIn: boolean
    canDoAll: boolean
  } | null
}

interface RowState {
  roleName: string
  canView: boolean
  canConfirm: boolean
  canManageApplications: boolean
  canMarkPaid: boolean
  canCancel: boolean
  canCheckIn: boolean
  canDoAll: boolean
}

interface Props {
  categoryId: string
  categoryName: string
  onClose: () => void
}

export default function TicketPermissionsModal({ categoryId, categoryName, onClose }: Props) {
  const { t } = useTranslation()
  useContentText() // neu zeichnen, sobald Übersetzungen eigener Rollennamen eintreffen
  const [rows, setRows] = useState<RowState[]>([])

  const COLS: { key: keyof Omit<RowState, 'roleName'>; label: string }[] = [
    { key: 'canView', label: t('admin.ticketPermissions.columns.canView') },
    { key: 'canConfirm', label: t('admin.ticketPermissions.columns.canConfirm') },
    { key: 'canManageApplications', label: t('admin.ticketPermissions.columns.canManageApplications') },
    { key: 'canMarkPaid', label: t('admin.ticketPermissions.columns.canMarkPaid') },
    { key: 'canCancel', label: t('admin.ticketPermissions.columns.canCancel') },
    { key: 'canCheckIn', label: t('admin.ticketPermissions.columns.canCheckIn') },
    { key: 'canDoAll', label: t('admin.ticketPermissions.columns.canDoAll') },
  ]

  const { data, isLoading } = useQuery({
    queryKey: ['ticket-permissions', categoryId],
    queryFn: () => apiClient.get<RolePermission[]>(`/roles/ticket-permissions/${categoryId}`).then(r => r.data),
  })

  useEffect(() => {
    if (!data) return
    setRows(data.map(rp => ({
      roleName: rp.roleName,
      canView: rp.permission?.canView ?? false,
      canConfirm: rp.permission?.canConfirm ?? false,
      canManageApplications: rp.permission?.canManageApplications ?? false,
      canMarkPaid: rp.permission?.canMarkPaid ?? false,
      canCancel: rp.permission?.canCancel ?? false,
      canCheckIn: rp.permission?.canCheckIn ?? false,
      canDoAll: rp.permission?.canDoAll ?? false,
    })))
  }, [data])

  const saveMutation = useMutation({
    mutationFn: () => apiClient.put(`/roles/ticket-permissions/${categoryId}`, rows),
    onSuccess: onClose,
  })

  const updateRow = (roleName: string, key: keyof Omit<RowState, 'roleName'>, value: boolean) => {
    setRows(prev => prev.map(r => {
      if (r.roleName !== roleName) return r
      if (key === 'canDoAll' && value) {
        return { ...r, canDoAll: true, canView: false, canConfirm: false, canManageApplications: false, canMarkPaid: false, canCancel: false, canCheckIn: false }
      }
      if (key === 'canDoAll' && !value) {
        return { ...r, canDoAll: false }
      }
      return { ...r, [key]: value }
    }))
  }

  return (
    <div
      className="fixed inset-0 bg-black/60 flex items-center justify-center z-50"
      onClick={e => { if (e.target === e.currentTarget) onClose() }}>
      <div className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded-lg p-6 max-md:p-4 max-w-[800px] w-full mx-4 max-h-[90vh] max-md:max-h-[90dvh] overflow-y-auto">
        <div className="flex justify-between items-center mb-5">
          <div>
            <h2 className="text-[1.1rem] font-semibold">{t('admin.ticketPermissions.title')}</h2>
            <p className="text-[0.82rem] text-[color:var(--acf-888888,#888888)]">{categoryName}</p>
          </div>
          <button onClick={onClose} className="text-[color:var(--acf-666666,#666666)] hover:text-[color:var(--acf-aaaaaa,#aaaaaa)] text-xl leading-none cursor-pointer bg-transparent border-0">✕</button>
        </div>

        {isLoading ? (
          <div className="text-[color:var(--acf-666666,#666666)] text-sm">{t('admin.common.loading')}</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-sm">
              <thead>
                <tr className="border-b border-[color:var(--ac-333333,#333333)] text-[color:var(--acf-666666,#666666)]">
                  <th className="text-left px-3 py-[0.5rem] font-normal max-md:sticky max-md:left-0 max-md:z-[1] max-md:bg-[color:var(--ac-1a1a1a,#1a1a1a)]">{t('admin.ticketPermissions.role')}</th>
                  {COLS.map(c => (
                    <th key={c.key} className="text-center px-3 py-[0.5rem] font-normal whitespace-nowrap">{c.label}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.map(row => (
                  <tr key={row.roleName} className="border-b border-[color:var(--ac-222222,#222222)]">
                    <td className="px-3 py-[0.5rem] align-middle text-[color:var(--acf-e8e8e8,#e8e8e8)] max-md:sticky max-md:left-0 max-md:z-[1] max-md:bg-[color:var(--ac-1a1a1a,#1a1a1a)]">{roleLabel(row.roleName, t)}</td>
                    {COLS.map(col => {
                      const isDisabled = col.key !== 'canDoAll' && row.canDoAll
                      return (
                        <td key={col.key} className="text-center px-3 py-[0.5rem] align-middle">
                          <input
                            type="checkbox"
                            checked={row.canDoAll ? true : row[col.key]}
                            disabled={isDisabled}
                            onChange={e => updateRow(row.roleName, col.key, e.target.checked)}
                            className="cursor-pointer w-4 h-4 disabled:opacity-40 disabled:cursor-not-allowed"
                          />
                        </td>
                      )
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        <div className="flex justify-end gap-3 mt-6">
          <button
            onClick={onClose}
            className="px-4 py-2 bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-aaaaaa,#aaaaaa)] border-0 rounded text-sm cursor-pointer">
            {t('admin.ticketPermissions.cancel')}
          </button>
          <button
            onClick={() => saveMutation.mutate()}
            disabled={saveMutation.isPending}
            className="px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer">
            {saveMutation.isPending ? t('admin.ticketPermissions.saving') : t('admin.common.save')}
          </button>
        </div>
      </div>
    </div>
  )
}
