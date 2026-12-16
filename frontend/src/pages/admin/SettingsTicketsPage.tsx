import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { inpCls, btnCls, SettingsTile, type SettingsTileData } from './settingsShared'
import InvoiceSettingsSection from './InvoiceSettingsSection'
import { useAuth } from '../../context/AuthContext'
import { groupKey } from '../../utils/groupColors'

const BLACKLIST_TILE: SettingsTileData = { to: '/admin/settings/tickets/blacklist', icon: 'block', titleKey: 'admin.blacklist.title', descKey: 'admin.blacklist.tileDesc' }

interface PlayerGroup { id: string; name: string; tickets: number }
interface EmailRule { enabled: boolean; sendImmediately: boolean }
type EmailConfig = Record<string, EmailRule>

const EMAIL_RULE_KEYS = [
  'Confirmation',
  'StatusChange:Pending',
  'StatusChange:Confirmed',
  'StatusChange:Waitlisted',
  'StatusChange:Paid',
  'StatusChange:PartialPayment',
  'StatusChange:Cancelled',
  'StatusChange:Transferred',
  'Deleted',
  'ApplicationRequired',
  'ApplicationDecision:Accepted',
  'ApplicationDecision:Rejected',
  'ApplicationDecision:Admitted',
  'PaymentRequest',
  'PaymentRequest:AddonBooking',
  'PaymentStageReminder',
]
const EMAIL_RULE_DEFAULTS: EmailConfig = {
  'Confirmation':                 { enabled: true,  sendImmediately: true  },
  'StatusChange:Pending':         { enabled: false, sendImmediately: false },
  'StatusChange:Confirmed':       { enabled: true,  sendImmediately: false },
  'StatusChange:Waitlisted':      { enabled: true,  sendImmediately: false },
  'StatusChange:Paid':            { enabled: true,  sendImmediately: false },
  'StatusChange:PartialPayment':  { enabled: false, sendImmediately: false },
  'StatusChange:Cancelled':       { enabled: true,  sendImmediately: false },
  'StatusChange:Transferred':     { enabled: false, sendImmediately: false },
  'Deleted':                      { enabled: false, sendImmediately: false },
  'ApplicationRequired':          { enabled: true,  sendImmediately: true  },
  'ApplicationDecision:Accepted': { enabled: true,  sendImmediately: false },
  'ApplicationDecision:Rejected': { enabled: true,  sendImmediately: false },
  'ApplicationDecision:Admitted': { enabled: true,  sendImmediately: false },
  'PaymentRequest':               { enabled: false, sendImmediately: false },
  'PaymentRequest:AddonBooking':  { enabled: false, sendImmediately: false },
  'PaymentStageReminder':         { enabled: true,  sendImmediately: false },
}

export default function SettingsTicketsPage() {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const { user } = useAuth()
  const isAdmin = !!user?.roles.includes('Admin')

  const [emailRules, setEmailRules] = useState<EmailConfig>(EMAIL_RULE_DEFAULTS)
  const { data: emailConfigData } = useQuery({
    queryKey: ['email-config'],
    queryFn: () => apiClient.get<EmailConfig>('/settings/email-config').then(r => r.data),
  })
  useEffect(() => { if (emailConfigData) setEmailRules(emailConfigData) }, [emailConfigData])

  const saveEmailConfigMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/email-config', emailRules),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['email-config'] }),
  })

  function setRule(key: string, patch: Partial<EmailRule>) {
    setEmailRules(prev => ({
      ...prev,
      [key]: { ...(prev[key] ?? EMAIL_RULE_DEFAULTS[key]), ...patch },
    }))
  }

  // Group management
  const [renamingGroup, setRenamingGroup] = useState<string | null>(null)
  const [renameValue, setRenameValue] = useState('')

  const [newGroup, setNewGroup] = useState('')
  const [groupSearch, setGroupSearch] = useState('')
  const [groupError, setGroupError] = useState<string | null>(null)

  const { data: groups = [] } = useQuery<PlayerGroup[]>({
    queryKey: ['groups', 'manage'],
    queryFn: () => apiClient.get<PlayerGroup[]>('/groups/manage').then(r => r.data),
    enabled: isAdmin,
  })
  const visibleGroups = groups.filter(g => groupKey(g.name).includes(groupKey(groupSearch)))

  const onGroupError = (err: unknown) =>
    setGroupError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.settings.groupSaveFailed'))
  const onGroupsChanged = () => {
    setGroupError(null)
    qc.invalidateQueries({ queryKey: ['groups'] })
  }

  const renameGroupMutation = useMutation({
    mutationFn: ({ id, name, merge }: { id: string; name: string; merge?: boolean }) =>
      apiClient.put(`/groups/${id}`, { name, merge: merge ?? false }),
    onSuccess: () => { onGroupsChanged(); setRenamingGroup(null) },
    onError: onGroupError,
  })
  // Gibt es den neuen Namen schon, werden beide Einträge zusammengelegt, aber erst nach Rückfrage
  async function renameGroup(g: PlayerGroup) {
    const name = renameValue.trim()
    if (!name || renameGroupMutation.isPending) return
    const target = groups.find(x => x.id !== g.id && groupKey(x.name) === groupKey(name))
    if (target && !(await confirm({ message: t('admin.settings.mergeGroupConfirm', { old: g.name, name: target.name }), danger: true }))) return
    renameGroupMutation.mutate({ id: g.id, name, merge: !!target })
  }

  const createGroupMutation = useMutation({
    mutationFn: (name: string) => apiClient.post('/groups', { name }),
    onSuccess: () => { onGroupsChanged(); setNewGroup('') },
    onError: onGroupError,
  })

  const deleteGroupMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/groups/${id}`),
    onSuccess: onGroupsChanged,
    onError: onGroupError,
  })

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.ticketsCategory')}</h1>

      {isAdmin && (
        <div className="mb-6">
          <SettingsTile tile={BLACKLIST_TILE} />
        </div>
      )}

      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.emailConfigTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.emailConfigDesc')}
        </p>

        {/* Handy: Zeile je Ereignis als Block, Schalter mit eigener Beschriftung statt Spaltenköpfen */}
        <div className="overflow-x-auto">
          <table className="w-full text-sm border-collapse max-md:block">
            <thead className="max-md:hidden">
              <tr className="border-b border-border">
                <th className="text-left py-2 px-2 text-[0.78rem] font-normal text-muted">{t('admin.settings.colEvent')}</th>
                <th className="text-center py-2 px-2 text-[0.78rem] font-normal text-muted w-[80px]">{t('admin.settings.colActive')}</th>
                <th className="text-center py-2 px-3 text-[0.78rem] font-normal text-muted w-[110px]">{t('admin.settings.colImmediate')}</th>
                <th className="text-center py-2 px-3 text-[0.78rem] font-normal text-muted w-[110px]">{t('admin.settings.colOutbox')}</th>
              </tr>
            </thead>
            <tbody className="max-md:block">
              {EMAIL_RULE_KEYS.map(key => {
                const rule = emailRules[key] ?? EMAIL_RULE_DEFAULTS[key]
                return (
                  <tr key={key} className="border-b border-ac-raised max-md:flex max-md:flex-wrap max-md:gap-x-5 max-md:py-2">
                    <td className="py-[0.45rem] px-2 text-content max-md:block max-md:w-full max-md:font-medium max-md:py-1 max-md:px-0">{/* Schlüssel wie "StatusChange:Paid": Doppelpunkt nicht als i18next-Namensraum lesen */}{t(`admin.settings.emailRules.${key}`, { nsSeparator: false })}</td>
                    <td className="text-center py-[0.45rem] px-2 max-md:block max-md:py-0 max-md:px-0">
                      <label className="inline-flex items-center gap-2 max-md:min-h-9 cursor-pointer">
                        <input type="checkbox" checked={rule.enabled}
                          onChange={e => setRule(key, { enabled: e.target.checked })}
                          className="w-4 h-4 max-md:w-5 max-md:h-5 cursor-pointer accent-red" />
                        <span className="md:hidden text-[0.82rem] text-muted">{t('admin.settings.colActive')}</span>
                      </label>
                    </td>
                    <td className="text-center py-[0.45rem] px-3 max-md:block max-md:py-0 max-md:px-0">
                      <label className={`inline-flex items-center gap-2 max-md:min-h-9 ${rule.enabled ? 'cursor-pointer' : 'max-md:opacity-50'}`}>
                        <input type="radio"
                          disabled={!rule.enabled}
                          checked={rule.enabled && rule.sendImmediately}
                          onChange={() => setRule(key, { sendImmediately: true })}
                          className="w-4 h-4 max-md:w-5 max-md:h-5 cursor-pointer disabled:opacity-30" />
                        <span className="md:hidden text-[0.82rem] text-muted">{t('admin.settings.colImmediate')}</span>
                      </label>
                    </td>
                    <td className="text-center py-[0.45rem] px-3 max-md:block max-md:py-0 max-md:px-0">
                      <label className={`inline-flex items-center gap-2 max-md:min-h-9 ${rule.enabled ? 'cursor-pointer' : 'max-md:opacity-50'}`}>
                        <input type="radio"
                          disabled={!rule.enabled}
                          checked={rule.enabled && !rule.sendImmediately}
                          onChange={() => setRule(key, { sendImmediately: false })}
                          className="w-4 h-4 max-md:w-5 max-md:h-5 cursor-pointer disabled:opacity-30" />
                        <span className="md:hidden text-[0.82rem] text-muted">{t('admin.settings.colOutbox')}</span>
                      </label>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>

        <div className="flex gap-3 items-center mt-4">
          <button onClick={() => saveEmailConfigMutation.mutate()} className={btnCls} disabled={saveEmailConfigMutation.isPending}>
            {saveEmailConfigMutation.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
          {saveEmailConfigMutation.isSuccess && <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">✓ {t('admin.settings.saved')}</span>}
        </div>
      </section>

      <InvoiceSettingsSection />

      {isAdmin && (
      <section className="bg-surface rounded-lg p-6 border border-border">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.groupsTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.groupsDesc')}
        </p>

        {groupError && <p role="alert" className="text-sm mb-3 text-fg-danger-strong">{groupError}</p>}

        <div className="flex flex-wrap gap-2 mb-4">
          <input value={newGroup} maxLength={120} placeholder={t('admin.settings.newGroupPlaceholder')} aria-label={t('admin.settings.newGroupPlaceholder')}
            onChange={e => setNewGroup(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter' && newGroup.trim()) createGroupMutation.mutate(newGroup.trim()) }}
            className={`${inpCls} flex-1 min-w-[180px]`} />
          <button onClick={() => createGroupMutation.mutate(newGroup.trim())} disabled={!newGroup.trim() || createGroupMutation.isPending}
            className={btnCls}>
            {t('admin.settings.addGroup')}
          </button>
        </div>

        {groups.length > 10 && (
          <input value={groupSearch} placeholder={t('admin.settings.searchGroups', { count: groups.length })} aria-label={t('admin.settings.searchGroups', { count: groups.length })}
            onChange={e => setGroupSearch(e.target.value)} className={`${inpCls} w-full mb-3`} />
        )}

        {groups.length === 0 ? (
          <p className="text-sm text-muted italic">{t('admin.settings.noGroupsYet')}</p>
        ) : (
          <div className="flex flex-col gap-1">
            {visibleGroups.map(g => (
              <div key={g.id} className="flex items-center gap-2 px-3 py-2 rounded border border-border bg-bg max-md:flex-wrap">
                {renamingGroup === g.id ? (
                  <>
                    <input
                      value={renameValue}
                      maxLength={120}
                      aria-label={t('admin.settings.rename')}
                      onChange={e => setRenameValue(e.target.value)}
                      onKeyDown={e => {
                        if (e.key === 'Enter') void renameGroup(g)
                        if (e.key === 'Escape') setRenamingGroup(null)
                      }}
                      className={`${inpCls} flex-1 max-md:flex-none max-md:w-full`}
                      autoFocus
                    />
                    <button
                      onClick={() => renameGroup(g)}
                      disabled={!renameValue.trim() || renameGroupMutation.isPending}
                      className="px-3 py-[0.3rem] max-md:min-h-9 bg-[#4466ff] border-0 rounded text-white text-xs cursor-pointer disabled:opacity-50">
                      {t('admin.settings.save')}
                    </button>
                    <button onClick={() => setRenamingGroup(null)}
                      className="px-3 py-[0.3rem] max-md:min-h-9 bg-ac-line-soft border border-border rounded text-content text-xs cursor-pointer">
                      {t('admin.settings.cancel')}
                    </button>
                  </>
                ) : (
                  <>
                    <span className="flex-1 min-w-0 break-words text-sm text-content">{g.name}</span>
                    <span className="text-xs text-muted whitespace-nowrap">{t('admin.settings.groupTickets', { count: g.tickets })}</span>
                    <button
                      onClick={() => { setRenamingGroup(g.id); setRenameValue(g.name); setGroupError(null) }}
                      className="px-3 py-[0.3rem] max-md:min-h-9 bg-ac-line-soft border border-border rounded text-content text-xs cursor-pointer">
                      {t('admin.settings.rename')}
                    </button>
                    <button
                      onClick={async () => { if (await confirm({ message: t('admin.settings.deleteGroupConfirm', { name: g.name }), danger: true })) deleteGroupMutation.mutate(g.id) }}
                      disabled={deleteGroupMutation.isPending}
                      className="px-3 py-[0.3rem] max-md:min-h-9 bg-transparent border border-ac-danger-deep rounded text-fg-danger-strong text-xs cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed">
                      {t('admin.settings.delete')}
                    </button>
                  </>
                )}
              </div>
            ))}
          </div>
        )}
      </section>
      )}
    </div>
  )
}
