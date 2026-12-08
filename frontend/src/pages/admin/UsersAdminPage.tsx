import { useState, useRef, useEffect, useMemo } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { apiClient } from '../../api/client'
import BackToDashboard from '../../components/admin/BackToDashboard'
import { useAuth } from '../../context/AuthContext'
import { errorText } from '../../utils/errorText'
import { uiLocale } from '../../utils/format'
import { useContentText } from '../../i18n/content'

interface AdminUser {
  id: string
  email: string
  firstName: string
  lastName: string
  createdAt: string
  unlimitedTickets: boolean
  lockedUntil: string | null
  twoFactorMethod: 'app' | 'email' | null
  roles: string[]
}

interface Invitation {
  id: string
  token: string
  restrictToEmail: string | null
  createdByEmail: string
  createdAt: string
  expiresAt: string
  usedAt: string | null
  usedByEmail: string | null
  isExpired: boolean
}

type SortField = 'name' | 'email' | 'roles' | 'unlimited' | 'registered'
type SortDir = 'asc' | 'desc'

const fullName = (u: AdminUser) => `${u.lastName} ${u.firstName}`.trim()

// Sortiert die Benutzer und liefert nur die Reihenfolge (IDs). Gleichstände über E-Mail und ID, damit das Ergebnis eindeutig ist.
function sortUserIds(users: AdminUser[], field: SortField, dir: SortDir): string[] {
  const text = (a: string, b: string) => a.localeCompare(b, uiLocale(), { sensitivity: 'base' })
  const rolesKey = (u: AdminUser) => [...u.roles].sort(text).join(', ')
  return [...users].sort((a, b) => {
    let cmp = 0
    switch (field) {
      case 'name':       cmp = text(a.lastName, b.lastName) || text(a.firstName, b.firstName); break
      case 'email':      cmp = text(a.email, b.email); break
      // Erst nach Anzahl der Rollen, dann nach den Rollennamen; ohne Rolle steht aufsteigend vorn
      case 'roles':      cmp = (a.roles.length - b.roles.length) || text(rolesKey(a), rolesKey(b)); break
      case 'unlimited':  cmp = Number(a.unlimitedTickets) - Number(b.unlimitedTickets); break
      case 'registered': cmp = new Date(a.createdAt).getTime() - new Date(b.createdAt).getTime(); break
    }
    if (dir === 'desc') cmp = -cmp
    return cmp || text(fullName(a), fullName(b)) || text(a.email, b.email) || a.id.localeCompare(b.id)
  }).map(u => u.id)
}

const btnCls = "px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-[0.9rem] font-semibold cursor-pointer"
const inpCls = "px-3 py-2 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm"

export default function UsersAdminPage() {
  const { t } = useTranslation()
  useContentText() // neu zeichnen, sobald Übersetzungen eigener Rollennamen eintreffen
  const qc = useQueryClient()
  const { user: currentUser, isAdmin } = useAuth()
  const [newEmail, setNewEmail] = useState('')
  const [validDays, setValidDays] = useState(14)
  const [copiedId, setCopiedId] = useState<string | null>(null)
  const [emailSentId, setEmailSentId] = useState<string | null>(null)
  const [inviteMailFailed, setInviteMailFailed] = useState<string | null>(null)
  const linkRef = useRef<HTMLInputElement>(null)
  const [sortBy, setSortBy] = useState<SortField>('name')
  const [sortDir, setSortDir] = useState<SortDir>('asc')
  // Gemerkte Reihenfolge (IDs): wird nur beim ersten Laden und bei aktiver Sortierung neu berechnet, damit eine
  // geänderte Zeile (Rollen, Tickets ...) nach dem Neuladen an ihrer Stelle bleibt.
  const [order, setOrder] = useState<string[] | null>(null)

  const { data: users } = useQuery({
    queryKey: ['admin-users'],
    queryFn: () => apiClient.get<AdminUser[]>('/admin/users').then(r => r.data),
  })

  const { data: invitations } = useQuery({
    queryKey: ['admin-invitations'],
    queryFn: () => apiClient.get<Invitation[]>('/admin/invitations').then(r => r.data),
  })

  const { data: roleConfigs } = useQuery<{ roleName: string }[]>({
    queryKey: ['admin-roles'],
    queryFn: () => apiClient.get<{ roleName: string }[]>('/roles').then(r => r.data),
  })

  const roleMutation = useMutation({
    mutationFn: ({ userId, role, remove }: { userId: string; role: string; remove: boolean }) =>
      remove
        ? apiClient.delete(`/admin/users/${userId}/roles/${role}`)
        : apiClient.post(`/admin/users/${userId}/roles`, { role }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-users'] }),
    onError: err => alert(errorText(err) ?? t('admin.users.roleChangeFailed')),
  })

  // Die eigene Admin-Rolle kann nur ein anderer Admin entziehen (prüft auch der Server)
  const isOwnAdminRole = (user: AdminUser, role: string) =>
    user.id === currentUser?.id && role === 'Admin' && user.roles.includes(role)
  const toggleRole = (user: AdminUser, role: string) => {
    if (isOwnAdminRole(user, role)) return alert(t('admin.users.ownAdminRole'))
    roleMutation.mutate({ userId: user.id, role, remove: user.roles.includes(role) })
  }

  const unlimitedMutation = useMutation({
    mutationFn: ({ userId, enabled }: { userId: string; enabled: boolean }) =>
      apiClient.put(`/admin/users/${userId}/unlimited-tickets`, { enabled }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-users'] })
  })

  const deleteUserMut = useMutation({
    mutationFn: (userId: string) => apiClient.delete(`/admin/users/${userId}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-users'] }),
    onError: (err: { response?: { data?: { error?: string } } }) =>
      alert(err?.response?.data?.error ?? t('admin.users.deleteUserFailed')),
  })

  const unlockMut = useMutation({
    mutationFn: (userId: string) => apiClient.post(`/admin/users/${userId}/unlock`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-users'] }),
    onError: () => alert(t('admin.users.unlockFailed')),
  })

  const resetTwoFactorMut = useMutation({
    mutationFn: (userId: string) => apiClient.post(`/admin/users/${userId}/two-factor/reset`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-users'] }),
    onError: () => alert(t('admin.users.twoFactorResetFailed')),
  })
  const resetTwoFactor = (user: AdminUser) => {
    if (confirm(t('admin.users.twoFactorResetConfirm', { name: `${user.firstName} ${user.lastName}`.trim() || user.email })))
      resetTwoFactorMut.mutate(user.id)
  }
  const twoFactorLabel = (user: AdminUser) =>
    user.twoFactorMethod && t('admin.users.twoFactorOn', {
      method: user.twoFactorMethod === 'email' ? t('admin.users.twoFactorEmail') : t('admin.users.twoFactorApp'),
    })

  const deleteUser = (user: AdminUser) => {
    if (confirm(t('admin.users.deleteUserConfirm', { name: `${user.firstName} ${user.lastName}`.trim() || user.email, email: user.email })))
      deleteUserMut.mutate(user.id)
  }

  const createInviteMut = useMutation({
    mutationFn: () => apiClient.post<{ id: string; token: string; expiresAt: string; emailSent: boolean }>(
      '/admin/invitations',
      { restrictToEmail: newEmail.trim() || null, validDays }
    ).then(r => r.data),
    onSuccess: (data) => {
      qc.invalidateQueries({ queryKey: ['admin-invitations'] })
      const link = `${window.location.origin}/register?invite=${data.token}`
      navigator.clipboard.writeText(link).catch(() => {})
      setCopiedId(data.id)
      setEmailSentId(data.emailSent ? data.id : null)
      setInviteMailFailed(newEmail.trim() && !data.emailSent ? newEmail.trim() : null)
      setNewEmail('')
      setTimeout(() => { setCopiedId(null); setEmailSentId(null) }, 4000)
    },
  })

  const revokeInviteMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/admin/invitations/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-invitations'] })
  })

  const copyLink = (token: string, id: string) => {
    const link = `${window.location.origin}/register?invite=${token}`
    navigator.clipboard.writeText(link).catch(() => {})
    setCopiedId(id)
    setTimeout(() => setCopiedId(null), 2000)
  }

  const exportUsers = () => {
    apiClient.get('/admin/exports/users', { responseType: 'blob' }).then(res => {
      const url = URL.createObjectURL(res.data as Blob)
      const a = document.createElement('a')
      a.href = url; a.download = t('admin.users.fileUsers'); a.click()
    })
  }

  useEffect(() => {
    if (users && order === null) setOrder(sortUserIds(users, sortBy, sortDir))
  }, [users, order, sortBy, sortDir])

  const applySort = (field: SortField, dir: SortDir) => {
    setSortBy(field)
    setSortDir(dir)
    if (users) setOrder(sortUserIds(users, field, dir))
  }
  const toggleSort = (field: SortField) =>
    applySort(field, sortBy === field && sortDir === 'asc' ? 'desc' : 'asc')

  // Inhalte kommen frisch vom Server, die Position aus der gemerkten Reihenfolge. Neue Benutzer hinten an, gelöschte fallen weg.
  const sortedUsers = useMemo(() => {
    if (!users) return undefined
    const ids = order ?? sortUserIds(users, sortBy, sortDir)
    const byId = new Map(users.map(u => [u.id, u]))
    const known = new Set(ids)
    return [...ids.flatMap(id => byId.get(id) ?? []), ...users.filter(u => !known.has(u.id))]
  }, [users, order, sortBy, sortDir])

  const sortLabels: Record<SortField, string> = {
    name: t('admin.users.colName'),
    email: t('admin.users.colEmail'),
    roles: t('admin.users.colRoles'),
    unlimited: t('admin.users.colUnlimitedTickets'),
    registered: t('admin.users.colRegistered'),
  }
  // Als Funktion statt Komponente, damit der Knopf beim Neuzeichnen nicht neu angelegt wird (Fokus bleibt)
  const sortHeader = (field: SortField) => {
    const active = sortBy === field
    return (
      <th key={field} className="text-left px-3 py-[0.6rem] font-normal"
        aria-sort={active ? (sortDir === 'asc' ? 'ascending' : 'descending') : undefined}>
        <button type="button" onClick={() => toggleSort(field)}
          title={active && sortDir === 'asc' ? t('admin.users.sortDesc') : t('admin.users.sortAsc')}
          className={`bg-transparent border-0 p-0 cursor-pointer font-normal text-sm whitespace-nowrap ${active ? 'text-[color:var(--acf-cccccc,#cccccc)]' : 'text-[color:var(--acf-888888,#888888)] hover:text-[color:var(--acf-aaaaaa,#aaaaaa)]'}`}>
          {sortLabels[field]}{active ? (sortDir === 'asc' ? ' ↑' : ' ↓') : ''}
        </button>
      </th>
    )
  }

  const roles = roleConfigs?.map(r => r.roleName) ?? ['Admin', 'Editor', 'Registrar', 'Observer', 'Kassenwart', 'EventManager', 'CheckIn', 'CheckInKeyUser', 'Ticketverwaltung']

  const activeInvites = invitations?.filter(i => !i.usedAt && !i.isExpired) ?? []
  const pastInvites = invitations?.filter(i => i.usedAt || i.isExpired) ?? []
  const lockedUsers = sortedUsers?.filter(u => u.lockedUntil) ?? []
  const lockedUntilText = (user: AdminUser) =>
    t('admin.users.lockedUntil', { date: new Date(user.lockedUntil!).toLocaleString(uiLocale(), { dateStyle: 'short', timeStyle: 'short' }) })

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <BackToDashboard />
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-8">
        <h1>{t('admin.users.title')}</h1>
        <button onClick={exportUsers} className={btnCls}>{t('admin.users.exportExcel')}</button>
      </div>

      {/* ─── Einladungen ─────────────────────────────── */}
      <div className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-6 border border-[color:var(--ac-333333,#333333)] mb-8">
        <h2 className="text-[1rem] font-semibold text-[color:var(--acf-aaaaaa,#aaaaaa)] mb-4">{t('admin.users.invitationsTitle')}</h2>

        <div className="flex gap-3 items-end mb-5 flex-wrap">
          <div>
            <p className="text-[0.75rem] text-[color:var(--acf-666666,#666666)] mb-1">{t('admin.users.restrictEmail')}</p>
            <input
              ref={linkRef}
              type="email"
              placeholder={t('admin.users.inviteEmailPlaceholder')}
              value={newEmail}
              onChange={e => setNewEmail(e.target.value)}
              className={`${inpCls} w-[220px]`}
            />
          </div>
          <div>
            <p className="text-[0.75rem] text-[color:var(--acf-666666,#666666)] mb-1">{t('admin.users.validDays')}</p>
            <input
              type="number"
              min={1}
              max={90}
              value={validDays}
              onChange={e => setValidDays(+e.target.value)}
              className={`${inpCls} w-[80px]`}
            />
          </div>
          <button
            onClick={() => createInviteMut.mutate()}
            disabled={createInviteMut.isPending}
            className={`${btnCls} self-end`}>
            {createInviteMut.isPending ? t('admin.users.creating') : `+ ${t('admin.users.createInvite')}`}
          </button>
          {createInviteMut.isSuccess && copiedId && (
            <span className="text-[0.82rem] text-[color:var(--acf-88dd88,#88dd88)] self-end">
              {emailSentId ? `✓ ${t('admin.users.sentByEmail')}` : `✓ ${t('admin.users.linkCopied')}`}
            </span>
          )}
          {inviteMailFailed && (
            <span role="alert" className="text-[0.82rem] text-[color:var(--acf-ff8888,#ff8888)] self-end">
              {t('admin.users.inviteMailFailed', { email: inviteMailFailed })}
            </span>
          )}
        </div>

        {activeInvites.length > 0 && (
          // Handy: Zeilen als umbrechende Blöcke statt Tabelle
          <table className="w-full border-collapse text-sm mb-2 max-md:block">
            <thead className="max-md:hidden">
              <tr className="border-b border-[color:var(--ac-333333,#333333)] text-[color:var(--acf-666666,#666666)]">
                <th className="text-left px-2 py-[0.5rem] font-normal">{t('admin.users.colToken')}</th>
                <th className="text-left px-2 py-[0.5rem] font-normal">{t('admin.users.colRestrictedTo')}</th>
                <th className="text-left px-2 py-[0.5rem] font-normal">{t('admin.users.colCreatedBy')}</th>
                <th className="text-left px-2 py-[0.5rem] font-normal">{t('admin.users.colExpires')}</th>
                <th className="px-2 py-[0.5rem]" />
              </tr>
            </thead>
            <tbody className="max-md:block">
              {activeInvites.map(inv => (
                <tr key={inv.id} className="border-b border-[color:var(--ac-222222,#222222)] max-md:flex max-md:flex-wrap max-md:items-baseline max-md:py-2">
                  <td className="px-2 py-[0.5rem] max-md:py-1">
                    <code className="text-[0.78rem] text-[color:var(--acf-888888,#888888)]">{inv.token.slice(0, 8)}…</code>
                  </td>
                  <td className="px-2 py-[0.5rem] max-md:py-1 text-[color:var(--acf-aaaaaa,#aaaaaa)] max-md:break-all">{inv.restrictToEmail ?? <span className="text-[color:var(--acf-555555,#555555)]">{t('admin.users.anyEmail')}</span>}</td>
                  <td className="px-2 py-[0.5rem] max-md:py-1 text-[color:var(--acf-666666,#666666)] text-[0.82rem] max-md:break-all">{inv.createdByEmail}</td>
                  <td className="px-2 py-[0.5rem] max-md:py-1 text-[color:var(--acf-666666,#666666)] text-[0.82rem]">
                    <span className="md:hidden">{t('admin.users.colExpires')} </span>
                    {new Date(inv.expiresAt).toLocaleDateString(uiLocale())}
                  </td>
                  <td className="px-2 py-[0.5rem] max-md:py-1 max-md:w-full">
                    <div className="flex gap-2 justify-end max-md:justify-start">
                      <button
                        onClick={() => copyLink(inv.token, inv.id)}
                        className="px-3 py-1 max-md:min-h-9 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-444444,#444444)] rounded text-[0.78rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer">
                        {copiedId === inv.id ? `✓ ${t('admin.users.copied')}` : t('admin.users.copyLink')}
                      </button>
                      <button
                        onClick={() => revokeInviteMut.mutate(inv.id)}
                        className="px-3 py-1 max-md:min-h-9 bg-[color:var(--ac-3a1515,#3a1515)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer">
                        {t('admin.users.revoke')}
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}

        {activeInvites.length === 0 && (
          <p className="text-[0.82rem] text-[color:var(--acf-555555,#555555)]">{t('admin.users.noActiveInvites')}</p>
        )}

        {pastInvites.length > 0 && (
          <details className="mt-3">
            <summary className="text-[0.78rem] text-[color:var(--acf-555555,#555555)] cursor-pointer">
              {t('admin.users.usedOrExpired', { count: pastInvites.length })}
            </summary>
            <table className="w-full border-collapse text-sm mt-2">
              <tbody>
                {pastInvites.map(inv => (
                  <tr key={inv.id} className="border-b border-[color:var(--ac-1a1a1a,#1a1a1a)] opacity-50">
                    <td className="px-2 py-[0.4rem]">
                      <code className="text-[0.75rem] text-[color:var(--acf-666666,#666666)]">{inv.token.slice(0, 8)}…</code>
                    </td>
                    <td className="px-2 py-[0.4rem] text-[color:var(--acf-666666,#666666)] text-[0.8rem]">
                      {inv.usedAt
                        ? t('admin.users.usedBy', { email: inv.usedByEmail, date: new Date(inv.usedAt).toLocaleDateString(uiLocale()) })
                        : t('admin.users.expiredOn', { date: new Date(inv.expiresAt).toLocaleDateString(uiLocale()) })}
                    </td>
                    <td className="px-2 py-[0.4rem]">
                      <button
                        onClick={() => revokeInviteMut.mutate(inv.id)}
                        className="px-2 py-[2px] bg-[color:var(--ac-2a1515,#2a1515)] border border-[color:var(--ac-552222,#552222)] rounded text-[0.72rem] text-[color:var(--acf-aa6666,#aa6666)] cursor-pointer">
                        {t('admin.users.delete')}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </details>
        )}
      </div>

      {/* ─── Gesperrte Konten ─────────────────────────── */}
      {lockedUsers.length > 0 && (
        <div className="bg-[color:var(--ac-2a1515,#2a1515)] rounded-lg p-6 border border-[color:var(--ac-663333,#663333)] mb-8">
          <h2 className="text-[1rem] font-semibold text-[color:var(--acf-ff8888,#ff8888)] mb-4">{t('admin.users.lockedTitle', { count: lockedUsers.length })}</h2>
          <ul className="list-none m-0 p-0 flex flex-col gap-2 text-sm">
            {lockedUsers.map(user => (
              <li key={user.id} className="flex justify-between items-center gap-4 flex-wrap">
                <span>
                  {`${user.firstName} ${user.lastName}`.trim()} <span className="text-[color:var(--acf-aaaaaa,#aaaaaa)]">{user.email}</span>
                  <span className="block text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)]">{lockedUntilText(user)}</span>
                </span>
                <button
                  onClick={() => unlockMut.mutate(user.id)}
                  disabled={unlockMut.isPending}
                  className="px-3 py-1 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-444444,#444444)] rounded text-[0.78rem] text-[color:var(--acf-e8e8e8,#e8e8e8)] cursor-pointer disabled:opacity-50">
                  {t('admin.users.unlock')}
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}

      {/* ─── Benutzer ─────────────────────────────────── */}
      {/* Handy: Sortierung als Auswahl statt Spaltenköpfen */}
      <div className="md:hidden flex items-center gap-2 mb-3">
        <select value={sortBy} onChange={e => applySort(e.target.value as SortField, sortDir)}
          aria-label={t('admin.users.sortBy')} className={`${inpCls} flex-1 min-h-9`}>
          {(Object.keys(sortLabels) as SortField[]).map(f => <option key={f} value={f}>{sortLabels[f]}</option>)}
        </select>
        <button type="button" onClick={() => applySort(sortBy, sortDir === 'asc' ? 'desc' : 'asc')}
          aria-label={sortDir === 'asc' ? t('admin.users.sortedAsc') : t('admin.users.sortedDesc')}
          title={sortDir === 'asc' ? t('admin.users.sortedAsc') : t('admin.users.sortedDesc')}
          className={`${inpCls} min-h-9 min-w-9 cursor-pointer`}>
          {sortDir === 'asc' ? '↑' : '↓'}
        </button>
      </div>
      {/* Handy: Karte je Benutzer mit großen Rollen-Knöpfen */}
      <ul className="md:hidden list-none m-0 p-0 flex flex-col gap-3">
        {sortedUsers?.map(user => (
          <li key={user.id} className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg border border-[color:var(--ac-333333,#333333)] p-4">
            <div className="flex justify-between items-start gap-3">
              <div className="min-w-0">
                <div className="font-semibold break-words">{`${user.firstName} ${user.lastName}`.trim() || '—'}</div>
                <div className="text-[0.85rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] break-all">{user.email}</div>
                {user.lockedUntil && <div className="text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)]">{lockedUntilText(user)}</div>}
                {user.twoFactorMethod && <div className="text-[0.78rem] text-[color:var(--acf-88cc88,#88cc88)]">🔒 {twoFactorLabel(user)}</div>}
              </div>
              <div className="text-[0.75rem] text-[color:var(--acf-666666,#666666)] text-right shrink-0">
                {t('admin.users.colRegistered')}<br />{new Date(user.createdAt).toLocaleDateString(uiLocale())}
              </div>
            </div>
            <p className="text-[0.75rem] text-[color:var(--acf-666666,#666666)] mt-3 mb-1.5">{t('admin.users.colRoles')}</p>
            <div className="flex gap-2 flex-wrap">
              {roles.map(role => {
                const hasRole = user.roles.includes(role)
                return (
                  <button key={role}
                    onClick={() => toggleRole(user, role)}
                    title={isOwnAdminRole(user, role) ? t('admin.users.ownAdminRole') : undefined}
                    aria-pressed={hasRole}
                    className={`min-h-9 px-3 py-1.5 rounded-full text-[0.85rem] cursor-pointer border ${hasRole ? 'bg-[#4466ff] border-[#4466ff] text-white' : 'bg-[color:var(--ac-262626,#262626)] border-[color:var(--ac-3a3a3a,#3a3a3a)] text-[color:var(--acf-999999,#999999)]'}`}>
                    {hasRole && '✓ '}{roleLabel(role, t)}
                  </button>
                )
              })}
            </div>
            <div className="flex flex-wrap justify-between items-center gap-3 mt-4 pt-3 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]">
              <div className="flex items-center gap-2 text-[0.85rem] text-[color:var(--acf-aaaaaa,#aaaaaa)]">
                {t('admin.users.unlimitedTickets')}
                <button
                  onClick={() => unlimitedMutation.mutate({ userId: user.id, enabled: !user.unlimitedTickets })}
                  className={`min-h-9 px-4 rounded border-0 cursor-pointer text-[0.85rem] ${user.unlimitedTickets ? 'bg-[#2a5] text-white' : 'bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-888888,#888888)]'}`}>
                  {user.unlimitedTickets ? t('admin.users.yes') : t('admin.users.no')}
                </button>
              </div>
              {isAdmin && user.twoFactorMethod && (
                <button
                  onClick={() => resetTwoFactor(user)}
                  disabled={resetTwoFactorMut.isPending}
                  className="min-h-9 px-4 bg-[color:var(--ac-262626,#262626)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] cursor-pointer">
                  {t('admin.users.twoFactorReset')}
                </button>
              )}
              {isAdmin && user.id !== currentUser?.id && (
                <button
                  onClick={() => deleteUser(user)}
                  disabled={deleteUserMut.isPending}
                  className="min-h-9 px-4 bg-[color:var(--ac-3a1515,#3a1515)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.85rem] text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer">
                  {t('admin.users.delete')}
                </button>
              )}
            </div>
          </li>
        ))}
      </ul>

      <div className="max-md:hidden overflow-x-auto">
        <table className="w-full border-collapse text-sm">
          <thead>
            <tr className="border-b border-[color:var(--ac-333333,#333333)] text-[color:var(--acf-888888,#888888)]">
              {sortHeader('name')}
              {sortHeader('email')}
              {sortHeader('roles')}
              {sortHeader('unlimited')}
              {sortHeader('registered')}
              <th className="px-3 py-[0.6rem]" />
            </tr>
          </thead>
          <tbody>
            {sortedUsers?.map(user => (
              <tr key={user.id} className="border-b border-[color:var(--ac-222222,#222222)]">
                <td className="px-3 py-[0.6rem] align-middle">{user.firstName} {user.lastName}</td>
                <td className="px-3 py-[0.6rem] align-middle">
                  {user.email}
                  {user.lockedUntil && <span className="block text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)]">{lockedUntilText(user)}</span>}
                  {user.twoFactorMethod && <span className="block text-[0.78rem] text-[color:var(--acf-88cc88,#88cc88)]">🔒 {twoFactorLabel(user)}</span>}
                </td>
                <td className="px-3 py-[0.6rem] align-middle">
                  <div className="flex gap-1 flex-wrap">
                    {roles.map(role => {
                      const hasRole = user.roles.includes(role)
                      return (
                        <button key={role}
                          onClick={() => toggleRole(user, role)}
                          title={isOwnAdminRole(user, role) ? t('admin.users.ownAdminRole') : undefined}
                          className={`px-2 py-[2px] rounded-[12px] text-xs cursor-pointer border-0 ${hasRole ? 'bg-[#4466ff] text-white' : 'bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-888888,#888888)]'}`}>
                          {roleLabel(role, t)}
                        </button>
                      )
                    })}
                  </div>
                </td>
                <td className="px-3 py-[0.6rem] align-middle">
                  <button
                    onClick={() => unlimitedMutation.mutate({ userId: user.id, enabled: !user.unlimitedTickets })}
                    className={`px-[10px] py-[2px] rounded border-0 cursor-pointer text-[0.85rem] ${user.unlimitedTickets ? 'bg-[#2a5] text-white' : 'bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-888888,#888888)]'}`}>
                    {user.unlimitedTickets ? t('admin.users.yes') : t('admin.users.no')}
                  </button>
                </td>
                <td className="px-3 py-[0.6rem] align-middle text-[color:var(--acf-666666,#666666)]">
                  {new Date(user.createdAt).toLocaleDateString(uiLocale())}
                </td>
                <td className="px-3 py-[0.6rem] align-middle text-right whitespace-nowrap">
                  {isAdmin && user.twoFactorMethod && (
                    <button
                      onClick={() => resetTwoFactor(user)}
                      disabled={resetTwoFactorMut.isPending}
                      className="px-3 py-1 mr-2 bg-[color:var(--ac-262626,#262626)] border border-[color:var(--ac-3a3a3a,#3a3a3a)] rounded text-[0.78rem] text-[color:var(--acf-cccccc,#cccccc)] cursor-pointer">
                      {t('admin.users.twoFactorReset')}
                    </button>
                  )}
                  {isAdmin && user.id !== currentUser?.id && (
                    <button
                      onClick={() => deleteUser(user)}
                      disabled={deleteUserMut.isPending}
                      className="px-3 py-1 bg-[color:var(--ac-3a1515,#3a1515)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer">
                      {t('admin.users.delete')}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
