import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { apiClient } from '../../api/client'
import BackToDashboard from '../../components/admin/BackToDashboard'
import { useAdminEvents } from '../../hooks/useAdminEvents'
import { useMyPermissions } from '../../hooks/useMyPermissions'
import { EventRight, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import type { Event } from '../../types'
import { eventDate } from '../../utils/eventDate'
import { uiLocale } from '../../utils/format'
import { useContentText } from '../../i18n/content'

function useFormatEventDate() {
  useTranslation() // neu zeichnen, wenn die Sprache wechselt
  return (dateStr: string, hasTime: boolean) => {
    const d = eventDate(dateStr)
    if (hasTime) return d.toLocaleString(uiLocale(), { dateStyle: 'medium', timeStyle: 'short' })
    return d.toLocaleDateString(uiLocale())
  }
}

const inputCls = "block w-full px-[0.6rem] py-[0.6rem] mt-[2px] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-[0.95rem]"
const btnCls = "px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-[0.95rem] font-semibold cursor-pointer"

export default function EventsAdminPage() {
  const { t } = useTranslation()
  useContentText() // neu zeichnen, sobald Übersetzungen eigener Rollennamen eintreffen
  const formatEventDate = useFormatEventDate()
  const qc = useQueryClient()
  const roles = useGlobalRoles()
  const access = useEventAccess()
  const perms = useMyPermissions().data
  // Wie auf dem Server: bearbeiten mit einer Rolle für alle Veranstaltungen oder der Freigabe "Bearbeiten", anlegen mit dem
  // eigenen Recht, duplizieren mit beidem, löschen nur als Admin
  const canWriteAll = roles.some(r => ['Admin', 'Editor'].includes(r))
  const canWrite = (eventId: string) => canWriteAll || access.has(eventId, EventRight.Edit)
  const canCreate = canWriteAll || !!perms?.canCreateEvents
  const canDelete = roles.includes('Admin')
  // Rollen, für die man anlegen kann: bei genau einer ist sie vorausgewählt, bei mehreren erst einmal "nur ich"
  const ownerRoles = perms?.eventOwnerRoles ?? []
  const [ownerRole, setOwnerRole] = useState<string | null>(null)
  const chosenOwnerRole = ownerRole ?? (ownerRoles.length === 1 ? ownerRoles[0] : '')

  const [creating, setCreating] = useState(false)
  const [form, setForm] = useState({ title: '', description: '', startDate: '', endDate: '', hasTime: false })
  const [deleteTarget, setDeleteTarget] = useState<{ id: string; title: string; registrationCount: number } | null>(null)

  const { data: events } = useAdminEvents()

  // Mit einer neuen Veranstaltung kommt auch eine neue Freigabe dazu
  const reload = () => {
    qc.invalidateQueries({ queryKey: ['admin-events'] })
    qc.invalidateQueries({ queryKey: ['my-permissions'] })
  }

  const createMutation = useMutation({
    mutationFn: (data: typeof form) => apiClient.post('/events', { ...data, ownerRole: chosenOwnerRole }),
    onSuccess: () => { reload(); setCreating(false); setOwnerRole(null) }
  })

  const publishMutation = useMutation({
    mutationFn: (ev: Event) =>
      apiClient.put(`/events/${ev.id}`, {
        title: ev.title, description: ev.description,
        startDate: ev.startDate, endDate: ev.endDate,
        hasTime: ev.hasTime, isPublished: !ev.isPublished, locationId: ev.locationId
      }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-events'] })
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${id}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-events'] })
      setDeleteTarget(null)
    },
  })

  const duplicateMutation = useMutation({
    mutationFn: (id: string) => apiClient.post(`/admin/events/${id}/duplicate`),
    onSuccess: () => reload(),
  })

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <BackToDashboard />
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-8">
        <h1>{t('admin.events.title')}</h1>
        {canCreate && <button onClick={() => setCreating(true)} className={btnCls}>+ {t('admin.events.new')}</button>}
      </div>

      {creating && canCreate && (
        <form onSubmit={e => { e.preventDefault(); createMutation.mutate(form) }}
          className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-6 mb-8 border border-[color:var(--ac-444444,#444444)]">
          <h2 className="mb-4">{t('admin.events.newEventTitle')}</h2>
          <div className="grid gap-3">
            <input placeholder={t('admin.events.titleField')} value={form.title} onChange={e => setForm(f => ({ ...f, title: e.target.value }))}
              required className={inputCls} />
            <textarea placeholder={t('admin.events.description')} value={form.description}
              onChange={e => setForm(f => ({ ...f, description: e.target.value }))}
              className={`${inputCls} min-h-[80px] resize-y`} />
            <label className="flex items-center gap-2 cursor-pointer">
              <input type="checkbox" checked={form.hasTime}
                onChange={e => setForm(f => ({ ...f, hasTime: e.target.checked, startDate: '', endDate: '' }))} />
              <span className="text-sm">{t('admin.events.addTime')}</span>
            </label>
            <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
              <label>
                <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.events.start')}</span>
                <input type={form.hasTime ? 'datetime-local' : 'date'} value={form.startDate}
                  onChange={e => setForm(f => ({ ...f, startDate: e.target.value }))} required className={inputCls} />
              </label>
              <label>
                <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.events.end')}</span>
                <input type={form.hasTime ? 'datetime-local' : 'date'} value={form.endDate}
                  onChange={e => setForm(f => ({ ...f, endDate: e.target.value }))} required className={inputCls} />
              </label>
            </div>
          </div>
          {ownerRoles.length > 0 && (
            <label className="block mt-3">
              <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.events.ownerRole')}</span>
              <select value={chosenOwnerRole} onChange={e => setOwnerRole(e.target.value)} className={inputCls}>
                <option value="">{t('admin.events.ownerOnlyMe')}</option>
                {ownerRoles.map(r => <option key={r} value={r}>{t('admin.events.ownerRoleOption', { role: roleLabel(r, t) })}</option>)}
              </select>
            </label>
          )}
          <div className="flex gap-3 mt-4">
            <button type="submit" className={btnCls}>{t('admin.events.create')}</button>
            <button type="button" onClick={() => setCreating(false)} className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)]`}>
              {t('admin.events.cancel')}
            </button>
          </div>
        </form>
      )}

      {events?.length === 0 && !access.staff && (
        <p className="text-[color:var(--acf-888888,#888888)] text-sm">{t(canCreate ? 'admin.events.noneOwn' : 'admin.events.noneShared')}</p>
      )}
      <div className="grid gap-4">
        {events?.map(ev => (
          <div key={ev.id}
            className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg px-5 py-5 max-md:px-4 max-md:py-4 border border-[color:var(--ac-333333,#333333)] flex max-md:flex-col justify-between md:items-center max-md:gap-3">
            {/* Handy: Titel und Status oben, Aktionen darunter in einer umbrechenden Zeile */}
            <div className="flex items-start justify-between gap-3 min-w-0">
              <div className="min-w-0">
                <h3 className="break-words">{ev.title}</h3>
                <p className="text-[color:var(--acf-888888,#888888)] text-[0.85rem] mt-1">
                  {formatEventDate(ev.startDate, ev.hasTime)} – {formatEventDate(ev.endDate, ev.hasTime)}
                </p>
              </div>
              <span className={`md:hidden shrink-0 text-xs ${ev.isPublished ? 'text-[color:var(--acf-88ff88,#88ff88)]' : 'text-[color:var(--acf-888888,#888888)]'}`}>
                {ev.isPublished ? t('admin.events.published') : t('admin.events.draft')}
              </span>
            </div>
            <div className="flex flex-wrap gap-2 items-center [&>*]:max-md:py-2">
              <span className={`max-md:hidden text-xs ${ev.isPublished ? 'text-[color:var(--acf-88ff88,#88ff88)]' : 'text-[color:var(--acf-888888,#888888)]'}`}>
                {ev.isPublished ? t('admin.events.published') : t('admin.events.draft')}
              </span>
              {canWrite(ev.id) && (
                <button onClick={() => publishMutation.mutate(ev)}
                  className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem] px-[0.8rem] py-[0.4rem]`}>
                  {ev.isPublished ? t('admin.events.hide') : t('admin.events.publish')}
                </button>
              )}
              <Link to={`/admin/events/${ev.id}`}
                className={`${btnCls} bg-[color:var(--ac-444466,#444466)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem] px-[0.8rem] py-[0.4rem] no-underline`}>
                {canWrite(ev.id) ? t('admin.events.edit') : t('admin.events.view')}
              </Link>
              {canCreate && canWrite(ev.id) && (
                <button onClick={() => duplicateMutation.mutate(ev.id)} disabled={duplicateMutation.isPending}
                  className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-[0.85rem] px-[0.8rem] py-[0.4rem]`}>
                  {t('admin.events.duplicate')}
                </button>
              )}
              {canDelete && (
                <button onClick={() => setDeleteTarget({ id: ev.id, title: ev.title, registrationCount: ev.registrationCount })}
                  className="px-[0.8rem] py-[0.4rem] bg-[color:var(--ac-3a1515,#3a1515)] text-[color:var(--acf-ff8888,#ff8888)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.85rem] cursor-pointer">
                  {t('admin.events.delete')}
                </button>
              )}
            </div>
          </div>
        ))}
      </div>

      {deleteTarget && (
        <DeleteEventDialog
          title={deleteTarget.title}
          registrationCount={deleteTarget.registrationCount}
          deleting={deleteMutation.isPending}
          error={deleteMutation.isError}
          onCancel={() => setDeleteTarget(null)}
          onConfirm={() => deleteMutation.mutate(deleteTarget.id)}
        />
      )}
    </div>
  )
}

function DeleteEventDialog({
  title, registrationCount, deleting, error, onCancel, onConfirm,
}: {
  title: string
  registrationCount: number
  deleting: boolean
  error: boolean
  onCancel: () => void
  onConfirm: () => void
}) {
  const { t } = useTranslation()
  const [confirmText, setConfirmText] = useState('')
  const hasRegistrations = registrationCount > 0
  const expectedTitle = title.trim()
  const canConfirm = !hasRegistrations || confirmText.trim() === expectedTitle

  return (
    <div className="fixed inset-0 bg-black/70 flex items-center justify-center z-[1000] p-4"
      onClick={onCancel}>
      <div className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-6 border border-[color:var(--ac-663333,#663333)] max-w-[440px] w-full max-h-[85vh] overflow-y-auto"
        onClick={e => e.stopPropagation()}>
        <h2 className="text-[color:var(--acf-ff8888,#ff8888)] mb-3">{t('admin.events.deleteDialog.title')}</h2>
        <p className="text-[color:var(--acf-cccccc,#cccccc)] text-sm mb-3">
          {t('admin.events.deleteDialog.confirmQuestion', { title })}
        </p>
        {hasRegistrations ? (
          <>
            <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm mb-4 px-3 py-2 rounded border border-[color:var(--ac-663333,#663333)] bg-[color:var(--ac-2a1515,#2a1515)]">
              {t('admin.events.deleteDialog.warningWithRegistrations', { count: registrationCount })}
            </p>
            <label className="block mb-4">
              <span className="text-[0.82rem] text-[color:var(--acf-888888,#888888)]">
                {t('admin.events.deleteDialog.typeToConfirm')} <strong className="text-[color:var(--acf-e8e8e8,#e8e8e8)] select-all">{expectedTitle}</strong>
              </span>
              <input value={confirmText} onChange={e => setConfirmText(e.target.value)}
                placeholder={expectedTitle} autoFocus
                className="block w-full mt-1 px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm" />
              {confirmText.length > 0 && (
                <span className={`block mt-1 text-[0.75rem] ${canConfirm ? 'text-[color:var(--acf-77cc77,#77cc77)]' : 'text-[color:var(--acf-aa5555,#aa5555)]'}`}>
                  {canConfirm ? `✓ ${t('admin.events.deleteDialog.matches')}` : t('admin.events.deleteDialog.noMatchYet')}
                </span>
              )}
            </label>
          </>
        ) : (
          <p className="text-[color:var(--acf-888888,#888888)] text-sm mb-4">
            {t('admin.events.deleteDialog.noRegistrationsHint')}
          </p>
        )}
        {error && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm mb-3">{t('admin.events.deleteDialog.deleteFailed')}</p>}
        <div className="flex gap-3 justify-end">
          <button type="button" onClick={onCancel}
            className="px-4 py-2 bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-cccccc,#cccccc)] border-0 rounded text-sm cursor-pointer">
            {t('admin.events.cancel')}
          </button>
          <button type="button" onClick={onConfirm} disabled={!canConfirm || deleting}
            className="px-4 py-2 bg-[#8b1a1a] text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed">
            {deleting ? t('admin.events.deleteDialog.deleting') : t('admin.events.deleteDialog.confirmDelete')}
          </button>
        </div>
      </div>
    </div>
  )
}
