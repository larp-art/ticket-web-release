import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import { useFeatureFlag } from '../../hooks/useFeatureFlags'
import { Translatable } from '../../components/admin/LocalizedField'
import { useContentText } from '../../i18n/content'

type EventScope = 'All' | 'Role' | 'Own'
const EVENT_SCOPES: EventScope[] = ['All', 'Role', 'Own']

interface RoleConfig {
  id: string
  roleName: string
  description: string | null
  isBuiltIn: boolean
  eventScope: EventScope
  canCreateEvents: boolean
  canViewAll: boolean
  canManageAllRegistrations: boolean
  canManageAllApplications: boolean
  canManageAllPayments: boolean
  canManageDistribution: boolean
  canEditLocations: boolean
  canEditEvents: boolean
  canEditPaymentRecipients: boolean
  canEditPages: boolean
  canAccessOrga: boolean
  canManageOrgaFinance: boolean
  canUseCheckInApp: boolean
  canCheckInAll: boolean
  canResolveCheckInConflicts: boolean
  canManageCheckInDevice: boolean
  canManageInfomails: boolean
  canSeeAccessCode: boolean
  canSeeDashboard: boolean
}

const btnCls = "px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-[0.95rem] font-semibold cursor-pointer"
const inpCls = "px-3 py-2 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm"

// Rechte, die unabhängig von der Zuständigkeit gelten. "Zugangscode sehen" gilt bei eingeschränkten Rollen in freigegebenen
// Veranstaltungen.
const SCOPE_INDEPENDENT: (keyof RoleConfig)[] = ['canCreateEvents', 'canSeeDashboard', 'canEditLocations', 'canEditPaymentRecipients',
  'canEditPages', 'canManageInfomails', 'canSeeAccessCode']

export default function RolesAdminPage() {
  const { t } = useTranslation()
  const tc = useContentText()
  const qc = useQueryClient()
  const [showNew, setShowNew] = useState(false)
  const [newName, setNewName] = useState('')
  const [newDesc, setNewDesc] = useState('')
  // Handy: eine Rolle auswählen und deren Rechte als Liste zeigen (statt der breiten Matrix)
  const [mobileRole, setMobileRole] = useState<string | null>(null)

  // Orga-Rechte nur zeigen, wenn das Addon "Orga-Bereich" aktiviert ist (Einstellungen → Addons)
  const orgaEnabled = useFeatureFlag('OrgaArea', false)
  const MODULE_FLAGS: { key: keyof RoleConfig; label: string }[] = ([
    { key: 'canSeeDashboard', label: t('admin.roles.flags.canSeeDashboard') },
    { key: 'canCreateEvents', label: t('admin.roles.flags.canCreateEvents') },
    { key: 'canViewAll', label: t('admin.roles.flags.canViewAll') },
    { key: 'canManageAllRegistrations', label: t('admin.roles.flags.canManageAllRegistrations') },
    { key: 'canManageAllApplications', label: t('admin.roles.flags.canManageAllApplications') },
    { key: 'canManageAllPayments', label: t('admin.roles.flags.canManageAllPayments') },
    { key: 'canManageDistribution', label: t('admin.roles.flags.canManageDistribution') },
    { key: 'canEditLocations', label: t('admin.roles.flags.canEditLocations') },
    { key: 'canEditEvents', label: t('admin.roles.flags.canEditEvents') },
    { key: 'canEditPaymentRecipients', label: t('admin.roles.flags.canEditPaymentRecipients') },
    { key: 'canEditPages', label: t('admin.roles.flags.canEditPages') },
    { key: 'canManageInfomails', label: t('admin.roles.flags.canManageInfomails') },
    { key: 'canSeeAccessCode', label: t('admin.roles.flags.canSeeAccessCode') },
    { key: 'canAccessOrga', label: t('admin.roles.flags.canAccessOrga') },
    { key: 'canManageOrgaFinance', label: t('admin.roles.flags.canManageOrgaFinance') },
    { key: 'canUseCheckInApp', label: t('admin.roles.flags.canUseCheckInApp') },
    { key: 'canCheckInAll', label: t('admin.roles.flags.canCheckInAll') },
    { key: 'canResolveCheckInConflicts', label: t('admin.roles.flags.canResolveCheckInConflicts') },
    { key: 'canManageCheckInDevice', label: t('admin.roles.flags.canManageCheckInDevice') },
  ] as { key: keyof RoleConfig; label: string }[]).filter(f => orgaEnabled || (f.key !== 'canAccessOrga' && f.key !== 'canManageOrgaFinance'))

  const { data: roles } = useQuery({
    queryKey: ['admin-roles'],
    queryFn: () => apiClient.get<RoleConfig[]>('/roles').then(r => r.data),
  })

  const patchMutation = useMutation({
    mutationFn: ({ name, patch }: { name: string; patch: Partial<RoleConfig> }) =>
      apiClient.patch(`/roles/${name}`, patch),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-roles'] }),
  })

  const createMutation = useMutation({
    mutationFn: () => apiClient.post('/roles', { roleName: newName.trim(), description: newDesc.trim() || null }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-roles'] })
      setShowNew(false)
      setNewName('')
      setNewDesc('')
    },
  })

  const deleteMutation = useMutation({
    mutationFn: (name: string) => apiClient.delete(`/roles/${name}`),
    onError: err => alert(errorText(err) ?? t('admin.roles.deleteFailed')),
    onSettled: () => qc.invalidateQueries({ queryKey: ['admin-roles'] }),
  })

  const toggleFlag = (role: RoleConfig, key: keyof RoleConfig) => {
    patchMutation.mutate({ name: role.roleName, patch: { [key]: !role[key] } })
  }

  const setScope = (role: RoleConfig, eventScope: EventScope) => {
    if (role.eventScope === 'All' && !confirm(t('admin.roles.scopeConfirm', { name: roleLabel(role.roleName, t) }))) return
    patchMutation.mutate({ name: role.roleName, patch: { eventScope } })
  }
  // Diese Rechte betreffen Veranstaltungen und wirken bei eingeschränkter Zuständigkeit nicht (siehe PermissionService)
  const ineffective = (role: RoleConfig, key: keyof RoleConfig) => role.eventScope !== 'All' && !SCOPE_INDEPENDENT.includes(key)
  const scopeSelect = (role: RoleConfig) => (
    <select value={role.eventScope} disabled={role.roleName === 'Admin'} aria-label={t('admin.roles.scopeLabel', { name: roleLabel(role.roleName, t) })}
      onChange={e => setScope(role, e.target.value as EventScope)} className={`${inpCls} max-md:max-w-none max-md:w-full disabled:opacity-50`}>
      {EVENT_SCOPES.map(scope => <option key={scope} value={scope}>{t(`admin.roles.scopes.${scope}`)}</option>)}
    </select>
  )

  const deleteRole = (role: RoleConfig) => {
    const warning = role.isBuiltIn
      ? t('admin.roles.deleteBuiltInWarning', { name: roleLabel(role.roleName, t) })
      : t('admin.roles.deleteWarning', { name: roleLabel(role.roleName, t) })
    if (!confirm(warning)) return
    deleteMutation.mutate(role.roleName)
  }

  const selectedRole = roles?.find(r => r.roleName === mobileRole) ?? roles?.[0]

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.roles.backToSettings')}</Link>
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-8">
        <h1>{t('admin.roles.title')}</h1>
        <button onClick={() => setShowNew(true)} className={btnCls}>+ {t('admin.roles.newRole')}</button>
      </div>

      {showNew && (
        <div className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-6 border border-[color:var(--ac-444444,#444444)] mb-6">
          <h2 className="text-[1rem] font-semibold mb-4">{t('admin.roles.createTitle')}</h2>
          <div className="flex gap-3 flex-wrap items-start">
            <div className="max-md:w-full">
              <p className="text-[0.75rem] text-[color:var(--acf-666666,#666666)] mb-1">{t('admin.roles.roleName')}</p>
              <Translatable source={newName} inputClassName={`${inpCls} w-[200px] max-md:w-full`}>
                <input
                  value={newName}
                  onChange={e => setNewName(e.target.value)}
                  placeholder={t('admin.roles.roleNamePlaceholder')}
                  className={`${inpCls} w-[200px] max-md:w-full`}
                />
              </Translatable>
            </div>
            <div className="max-md:w-full">
              <p className="text-[0.75rem] text-[color:var(--acf-666666,#666666)] mb-1">{t('admin.roles.description')}</p>
              <Translatable source={newDesc} inputClassName={`${inpCls} w-[260px] max-md:w-full`}>
                <input
                  value={newDesc}
                  onChange={e => setNewDesc(e.target.value)}
                  placeholder={t('admin.roles.descriptionPlaceholder')}
                  className={`${inpCls} w-[260px] max-md:w-full`}
                />
              </Translatable>
            </div>
            {/* Knöpfe auf Höhe der Eingabefelder, auch wenn darunter Sprachkürzel stehen */}
            <div className="flex gap-3 md:mt-[1.4rem]">
              <button
                onClick={() => createMutation.mutate()}
                disabled={!newName.trim() || createMutation.isPending}
                className={btnCls}>
                {createMutation.isPending ? t('admin.roles.creating') : t('admin.roles.create')}
              </button>
              <button
                onClick={() => { setShowNew(false); setNewName(''); setNewDesc('') }}
                className="px-4 py-2 bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-aaaaaa,#aaaaaa)] border-0 rounded text-sm cursor-pointer">
                {t('admin.roles.cancel')}
              </button>
            </div>
          </div>
        </div>
      )}

      <div className="text-[0.82rem] text-[color:var(--acf-888888,#888888)] mb-6" data-testid="scope-help">
        <p className="mb-2">{t('admin.roles.scopeHint')}</p>
        <ul className="list-disc pl-5 m-0">
          {EVENT_SCOPES.map(scope => (
            <li key={scope}><strong className="text-[color:var(--acf-cccccc,#cccccc)]">{t(`admin.roles.scopes.${scope}`)}:</strong> {t(`admin.roles.scopeHints.${scope}`)}</li>
          ))}
        </ul>
      </div>

      {/* Handy: Rolle wählen, Rechte als Schalterliste */}
      {selectedRole && (
        <div className="md:hidden">
          <label className="block text-[0.75rem] text-[color:var(--acf-666666,#666666)] mb-1" htmlFor="roles-mobile-select">{t('admin.roles.selectRole')}</label>
          <select
            id="roles-mobile-select"
            value={selectedRole.roleName}
            onChange={e => setMobileRole(e.target.value)}
            className={`${inpCls} w-full mb-4`}>
            {roles?.map(r => <option key={r.roleName} value={r.roleName}>{roleLabel(r.roleName, t)}</option>)}
          </select>
          <div className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg border border-[color:var(--ac-333333,#333333)]">
            <div className="p-4 border-b border-[color:var(--ac-2a2a2a,#2a2a2a)]">
              <div className="font-semibold text-[color:var(--acf-e8e8e8,#e8e8e8)]">{roleLabel(selectedRole.roleName, t)}</div>
              {selectedRole.description && <div className="text-[0.82rem] text-[color:var(--acf-888888,#888888)]">{tc(selectedRole.description)}</div>}
              {selectedRole.isBuiltIn && <div className="text-[0.72rem] text-[color:var(--acf-555555,#555555)]">{t('admin.roles.builtIn')}</div>}
            </div>
            <div className="px-4 py-3 border-b border-[color:var(--ac-222222,#222222)]">
              <span className="block text-[0.9rem] text-[color:var(--acf-cccccc,#cccccc)] mb-1">{t('admin.roles.scope')}</span>
              {scopeSelect(selectedRole)}
            </div>
            <ul className="list-none m-0 p-0">
              {MODULE_FLAGS.map(f => (
                <li key={f.key} className="border-b border-[color:var(--ac-222222,#222222)] last:border-b-0">
                  <label title={ineffective(selectedRole, f.key) ? t('admin.roles.ineffective') : undefined}
                    className={`flex items-center justify-between gap-4 px-4 py-3 min-h-12 cursor-pointer ${ineffective(selectedRole, f.key) ? 'opacity-40' : ''}`}>
                    <span className="text-[0.9rem] text-[color:var(--acf-cccccc,#cccccc)]">{f.label}</span>
                    <input
                      type="checkbox"
                      checked={!!selectedRole[f.key]}
                      onChange={() => toggleFlag(selectedRole, f.key)}
                      className="cursor-pointer w-5 h-5 shrink-0"
                    />
                  </label>
                </li>
              ))}
            </ul>
            <div className="p-4 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]">
              <button
                onClick={() => deleteRole(selectedRole)}
                disabled={selectedRole.roleName === 'Admin' || deleteMutation.isPending}
                title={selectedRole.roleName === 'Admin' ? t('admin.roles.adminRoleProtected') : t('admin.roles.delete')}
                className="min-h-10 px-4 bg-[color:var(--ac-3a1515,#3a1515)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.85rem] text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer disabled:opacity-30 disabled:cursor-not-allowed">
                {t('admin.roles.delete')}
              </button>
            </div>
          </div>
        </div>
      )}

      <div className="max-md:hidden overflow-x-auto">
        <table className="w-full border-collapse text-sm">
          <thead>
            <tr className="border-b border-[color:var(--ac-333333,#333333)] text-[color:var(--acf-666666,#666666)]">
              <th className="text-left px-3 py-[0.6rem] font-normal whitespace-nowrap">{t('admin.roles.role')}</th>
              <th className="text-left px-2 py-[0.6rem] font-normal text-[0.75rem]">{t('admin.roles.scope')}</th>
              {MODULE_FLAGS.map(f => (
                <th key={f.key} className="text-center px-2 py-[0.6rem] font-normal text-[0.75rem] leading-tight max-w-[90px]">
                  {f.label}
                </th>
              ))}
              <th className="px-2 py-[0.6rem]" />
            </tr>
          </thead>
          <tbody>
            {roles?.map(role => (
              <tr key={role.roleName} className="border-b border-[color:var(--ac-222222,#222222)]">
                <td className="px-3 py-[0.6rem] align-middle">
                  <div className="font-semibold text-[color:var(--acf-e8e8e8,#e8e8e8)]">{roleLabel(role.roleName, t)}</div>
                  {role.description && (
                    <div className="text-[0.78rem] text-[color:var(--acf-666666,#666666)]">{tc(role.description)}</div>
                  )}
                  {role.isBuiltIn && (
                    <div className="text-[0.7rem] text-[color:var(--acf-555555,#555555)]">{t('admin.roles.builtIn')}</div>
                  )}
                </td>
                <td className="px-2 py-[0.6rem] align-middle">{scopeSelect(role)}</td>
                {MODULE_FLAGS.map(f => (
                  <td key={f.key} title={ineffective(role, f.key) ? t('admin.roles.ineffective') : undefined}
                    className={`text-center px-2 py-[0.6rem] align-middle ${ineffective(role, f.key) ? 'opacity-40' : ''}`}>
                    <input
                      type="checkbox"
                      checked={!!role[f.key]}
                      onChange={() => toggleFlag(role, f.key)}
                      className="cursor-pointer w-4 h-4"
                    />
                  </td>
                ))}
                <td className="px-2 py-[0.6rem] align-middle">
                  <button
                    onClick={() => deleteRole(role)}
                    disabled={role.roleName === 'Admin' || deleteMutation.isPending}
                    title={role.roleName === 'Admin' ? t('admin.roles.adminRoleProtected') : t('admin.roles.delete')}
                    className="px-3 py-1 bg-[color:var(--ac-3a1515,#3a1515)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer disabled:opacity-30 disabled:cursor-not-allowed">
                    {t('admin.roles.delete')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
