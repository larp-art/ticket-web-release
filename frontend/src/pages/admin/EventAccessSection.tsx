import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useAuth } from '../../context/AuthContext'
import { EventRight } from '../../hooks/useEventAccess'

interface AccessEntry {
  id: string
  userId: string | null
  roleName: string | null
  rights: number
  name: string | null
  email: string | null
  isCreator: boolean
  grantedBy: string | null
  canChange: boolean
}

interface AccessList {
  isAdmin: boolean
  entries: AccessEntry[]
  availableRoles: string[]
}

// Einzeln anhakbar. "Ansehen" gehört zu jeder Freigabe, "Eventadmin" schließt alle ein.
const RIGHTS = [
  ['edit', EventRight.Edit], ['tickets', EventRight.Tickets], ['applications', EventRight.Applications], ['payments', EventRight.Payments],
  ['distribution', EventRight.Distribution], ['infomails', EventRight.Infomails], ['checkIn', EventRight.CheckIn],
] as const

const inputCls = 'block w-full min-w-0 px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border'
const addBtnCls = 'px-4 py-2 bg-[#4466ff] text-white border-0 rounded text-[0.85rem] font-semibold cursor-pointer whitespace-nowrap disabled:opacity-50 disabled:cursor-default'
const hintCls = 'text-[0.78rem] text-[color:var(--acf-888888,#888888)]'

const errorText = (err: unknown) => (err as { response?: { data?: { error?: string }; status?: number } })?.response

/** Freigabeliste einer Veranstaltung, für Admins und ihre Eventadmins */
export default function EventAccessSection({ eventId }: { eventId: string }) {
  const { t } = useTranslation()
  const ta = (key: string, options?: Record<string, unknown>) => t(`admin.eventAccess.${key}`, options)
  const qc = useQueryClient()
  const { user } = useAuth()
  const [email, setEmail] = useState('')
  const [role, setRole] = useState('')
  const [error, setError] = useState<string | null>(null)

  const { data, isError } = useQuery({
    queryKey: ['event-access', eventId],
    queryFn: () => apiClient.get<AccessList>(`/admin/events/${eventId}/access`).then(r => r.data),
  })

  const reload = () => {
    qc.invalidateQueries({ queryKey: ['event-access', eventId] })
    qc.invalidateQueries({ queryKey: ['my-permissions'] })
  }
  const fail = (err: unknown) => {
    const response = errorText(err)
    setError(response?.status === 429 ? ta('tooMany') : response?.data?.error ?? ta('failed'))
    reload()
  }

  // Neue Einträge beginnen mit "Ansehen", die Rechte kommen danach einzeln dazu
  const add = useMutation({
    mutationFn: (entry: { email: string } | { roleName: string }) =>
      apiClient.post(`/admin/events/${eventId}/access/${'email' in entry ? 'users' : 'roles'}`, { ...entry, rights: EventRight.View }),
    onMutate: () => setError(null),
    onSuccess: (_, entry) => { if ('email' in entry) setEmail(''); else setRole(''); reload() },
    onError: fail,
  })
  const update = useMutation({
    mutationFn: ({ id, rights }: { id: string; rights: number }) => apiClient.put(`/admin/events/${eventId}/access/${id}`, { rights }),
    onMutate: ({ id, rights }) => {
      setError(null)
      // Sofort anzeigen, damit mehrere Haken nacheinander aufeinander aufbauen
      qc.setQueryData<AccessList>(['event-access', eventId], d => d && { ...d, entries: d.entries.map(e => e.id === id ? { ...e, rights } : e) })
    },
    onSuccess: reload,
    onError: fail,
    scope: { id: `event-access-${eventId}` },
  })
  const remove = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/admin/events/${eventId}/access/${id}`),
    onMutate: () => setError(null),
    onSuccess: reload,
    onError: fail,
  })

  const label = (entry: AccessEntry) => entry.roleName ? ta('role', { role: entry.roleName }) : entry.name || entry.email || ta('unknown')
  const ALL = Object.values(EventRight).reduce((sum, right) => sum | right, 0)

  const toggle = (entry: AccessEntry, right: number, on: boolean) => {
    const self = entry.userId !== null && entry.userId === user?.id
    if (right === EventRight.Admin) {
      if (on && !confirm(ta('adminConfirm', { name: label(entry) }))) return
      if (!on && self && !confirm(ta('selfConfirm'))) return
      // Beim Entziehen bleiben die einzelnen Rechte stehen und lassen sich dann abwählen
      update.mutate({ id: entry.id, rights: on ? ALL : entry.rights & ~EventRight.Admin })
    } else {
      update.mutate({ id: entry.id, rights: on ? entry.rights | right : entry.rights & ~right })
    }
  }

  return (
    <div data-testid="event-access">
      <p className={`${hintCls} mb-2`}>{ta('hint')}</p>
      <details className="mb-4">
        <summary className={`${hintCls} cursor-pointer select-none max-md:py-2`}>{ta('rightsHelp')}</summary>
        <ul className={`${hintCls} list-disc pl-5 mt-2 mb-0`}>
          {['admin', 'view', ...RIGHTS.map(([key]) => key)].map(key => (
            <li key={key}><strong>{ta(`rights.${key}`)}:</strong> {ta(`rights.${key}Hint`)}</li>
          ))}
        </ul>
      </details>
      {isError && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)]">{ta('loadFailed')}</p>}

      <div className="grid gap-3 mb-5">
        {data?.entries.map(entry => {
          const isEventAdmin = (entry.rights & EventRight.Admin) !== 0
          const self = entry.userId !== null && entry.userId === user?.id
          return (
            <div key={entry.id} data-access={entry.roleName ?? entry.email ?? entry.id}
              className="rounded border border-[color:var(--ac-2a2a2a,#2a2a2a)] bg-[color:var(--ac-111111,#111111)] p-3">
              <div className="flex items-start justify-between gap-3 mb-2">
                <div className="min-w-0">
                  <div className="text-sm font-semibold text-[color:var(--acf-e8e8e8,#e8e8e8)] break-words">
                    {label(entry)}
                    {entry.isCreator && <span className="ml-2 font-normal text-[0.75rem] text-[color:var(--acf-88aaff,#88aaff)]">{ta('creator')}</span>}
                    {self && <span className={`ml-2 font-normal ${hintCls}`}>{ta('you')}</span>}
                  </div>
                  <div className={`${hintCls} break-words`}>
                    {entry.roleName ? ta('roleHint') : entry.email}
                    {entry.grantedBy && ` · ${ta('grantedBy', { name: entry.grantedBy })}`}
                  </div>
                </div>
                {entry.canChange ? (
                  <button type="button" disabled={remove.isPending} aria-label={ta('removeLabel', { name: label(entry) })}
                    onClick={() => { if (confirm(self ? ta('selfConfirm') : ta('removeConfirm', { name: label(entry) }))) remove.mutate(entry.id) }}
                    className="p-[0.4rem] max-md:min-w-10 max-md:min-h-10 bg-[color:var(--ac-442222,#442222)] text-[color:var(--acf-ff8888,#ff8888)] border border-[color:var(--ac-663333,#663333)] rounded cursor-pointer text-[0.85rem] shrink-0">
                    ✕
                  </button>
                ) : <span className={`${hintCls} shrink-0`}>{ta('adminOnly')}</span>}
              </div>

              <div className="flex flex-wrap gap-x-4 gap-y-1">
                <RightBox label={ta('rights.admin')} title={ta('rights.adminHint')} checked={isEventAdmin} disabled={!entry.canChange}
                  onChange={on => toggle(entry, EventRight.Admin, on)} strong />
                <RightBox label={ta('rights.view')} title={ta('rights.viewHint')} checked disabled />
                {RIGHTS.map(([key, right]) => (
                  <RightBox key={key} label={ta(`rights.${key}`)} title={ta(`rights.${key}Hint`)}
                    checked={(entry.rights & right) !== 0} disabled={!entry.canChange || isEventAdmin}
                    onChange={on => toggle(entry, right, on)} />
                ))}
              </div>
            </div>
          )
        })}
        {data?.entries.length === 0 && <p className={hintCls}>{ta('empty')}</p>}
      </div>

      <form className="flex gap-2 items-end max-md:flex-col max-md:items-stretch"
        onSubmit={e => { e.preventDefault(); if (email.trim()) add.mutate({ email: email.trim() }) }}>
        <label className={`${hintCls} flex-1 min-w-0`}>
          {ta('email')}
          <input type="email" value={email} onChange={e => setEmail(e.target.value)} placeholder={ta('emailPlaceholder')}
            autoComplete="off" className={`${inputCls} mt-1`} />
        </label>
        <button type="submit" disabled={!email.trim() || add.isPending} className={addBtnCls}>{ta('addUser')}</button>
      </form>
      <p className={`${hintCls} mt-1 mb-4`}>{ta('emailHint')}</p>

      {data?.isAdmin && data.availableRoles.length > 0 && (
        <>
          <div className="flex gap-2 items-end max-md:flex-col max-md:items-stretch">
            <label className={`${hintCls} flex-1 min-w-0`}>
              {ta('roleLabel')}
              <select value={role} onChange={e => setRole(e.target.value)} className={`${inputCls} mt-1`}>
                <option value="">{ta('chooseRole')}</option>
                {data.availableRoles.map(r => <option key={r} value={r}>{r}</option>)}
              </select>
            </label>
            <button type="button" disabled={!role || add.isPending} onClick={() => add.mutate({ roleName: role })} className={addBtnCls}>
              {ta('addRole')}
            </button>
          </div>
          <p className={`${hintCls} mt-1`}>{ta('roleAddHint')}</p>
        </>
      )}
      {error && <p role="alert" className="text-sm text-[color:var(--acf-ff8888,#ff8888)] mt-3">{error}</p>}
    </div>
  )
}

function RightBox({ label, title, checked, disabled, onChange, strong }: {
  label: string
  title: string
  checked: boolean
  disabled?: boolean
  onChange?: (on: boolean) => void
  strong?: boolean
}) {
  return (
    <label title={title}
      className={`flex items-center gap-2 max-md:min-h-9 text-[0.83rem] text-[color:var(--acf-cccccc,#cccccc)] ${strong ? 'font-semibold' : ''} ${
        disabled ? 'opacity-60' : 'cursor-pointer'}`}>
      <input type="checkbox" checked={checked} disabled={disabled} onChange={e => onChange?.(e.target.checked)} />
      {label}
    </label>
  )
}
