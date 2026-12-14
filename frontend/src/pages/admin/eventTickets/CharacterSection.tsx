import { useTranslation } from 'react-i18next'
import type { EventRegistration } from '../../../types/registration'
import { applicationState } from '../../../utils/applicationState'
import { groupKey } from '../../../utils/groupColors'
import { uiLocale } from '../../../utils/format'
import ApplicationDecision from '../../../components/admin/ApplicationDecision'
import { CampBadge } from '../../../components/CampBadge'
import { useTickets } from './ticketsContext'
import { sel } from './constants'
import { Detail } from './ui'

/** Rechte Spalte der Details: Charakter, Gruppe, Lager, Bild und Bewerbungen */
export function CharacterSection({ reg, charTypeInput, onCharTypeInput }: {
  reg: EventRegistration
  charTypeInput: string | undefined
  onCharTypeInput: (value: string) => void
}) {
  const { t } = useTranslation()
  const { data, rights, mutations, campOf, openHistory, showImage } = useTickets()
  const { charType, characterEdit, camp: campMutation, review, admission } = mutations
  const campGroups = data.campGroups ?? []
  const apps = reg.applications ?? (reg.application ? [reg.application] : [])
  const admittedApp = apps.find(a => a.isAdmitted)
  const charTypeValue = charTypeInput ?? reg.characterType ?? ''

  return (
    <div className="flex flex-col gap-4">
      {reg.characterName && <Detail label={t('admin.eventTickets.detailCharacterName')} value={reg.characterName} />}

      {/* Charaktertyp-Editor */}
      {rights.canWrite ? (
        <div>
          <p className="text-fg-muted text-[0.8rem] mb-1">{t('admin.eventTickets.characterTypeLabel')}</p>
          <div className="flex gap-2">
            {data.characterTypes.length > 0 ? (
              <select
                value={charTypeValue}
                onChange={e => onCharTypeInput(e.target.value)}
                className={`${sel} flex-1 min-w-0`}>
                <option value="">{t('admin.eventTickets.noTypeOption')}</option>
                {data.characterTypes.map(ct => <option key={ct} value={ct}>{ct}</option>)}
              </select>
            ) : (
              <input
                value={charTypeValue}
                onChange={e => onCharTypeInput(e.target.value)}
                placeholder={t('admin.eventTickets.characterTypePlaceholder')}
                className={`${sel} flex-1 min-w-0`}
              />
            )}
            <button
              onClick={() => charType.mutate({ id: reg.id, characterType: charTypeValue })}
              className="px-3 py-1 bg-ac-line-soft border border-ac-line-strong rounded text-fg-normal text-[0.82rem] cursor-pointer shrink-0">
              {t('admin.eventTickets.save')}
            </button>
          </div>
        </div>
      ) : reg.characterType ? (
        <Detail label={t('admin.eventTickets.detailCharacterType')} value={reg.characterType} />
      ) : null}

      <div>
        <span className="text-fg-muted text-[0.8rem] block mb-1">{t('admin.characterHistory.editLabel')}</span>
        <div className="flex flex-wrap items-center gap-2">
          <select disabled={!rights.canWrite || characterEdit.isPending} className={`${sel} min-w-0 max-w-full`}
            aria-label={t('admin.characterHistory.editLabel')} data-testid="character-edit-override"
            value={reg.characterEditOverride == null ? '' : String(reg.characterEditOverride)}
            onChange={e => characterEdit.mutate({ id: reg.id, override: e.target.value === '' ? null : e.target.value === 'true' })}>
            <option value="">{t(data.characterEditByEvent ? 'admin.characterHistory.editByEventOn' : 'admin.characterHistory.editByEventOff')}</option>
            <option value="true">{t('admin.characterHistory.editOn')}</option>
            <option value="false">{t('admin.characterHistory.editOff')}</option>
          </select>
          <button type="button" onClick={() => openHistory(reg.id)} data-testid="open-character-history"
            className="text-[0.78rem] text-fg-info bg-transparent border border-ac-indigo-line rounded px-2 py-1 cursor-pointer">
            {t('admin.characterHistory.open')}
          </button>
        </div>
      </div>

      {reg.characterGroup && <Detail label={t('admin.eventTickets.detailGroup')} value={reg.characterGroup} />}
      {reg.assignedGroup && <Detail label={t('admin.eventTickets.detailAssignedGroup')} value={reg.assignedGroup} />}
      {campGroups.length > 0 && (() => {
        const camp = campOf(reg.id)
        return (
          <div>
            <span className="text-fg-muted text-[0.8rem] block mb-1">{t('admin.campGroups.one')}</span>
            <div className="flex items-center gap-2">
              {camp && <CampBadge camp={camp} size={24} />}
              {rights.canWrite ? (
                <select value={reg.campGroupId ?? ''} disabled={campMutation.isPending} className={`${sel} min-w-0`}
                  aria-label={t('admin.campGroups.one')}
                  onChange={e => campMutation.mutate({ id: reg.id, campGroupId: e.target.value || null })}>
                  <option value="">{t('admin.campGroups.byGroup', {
                    name: campGroups.find(c => c.groups.some(g => groupKey(g) === groupKey(reg.assignedGroup)))?.name ?? '—',
                  })}</option>
                  {campGroups.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
                </select>
              ) : <span>{camp?.name ?? '—'}</span>}
            </div>
          </div>
        )
      })()}
      {reg.assignedRoom && <Detail label={t('admin.eventTickets.detailRoom')} value={reg.assignedRoom} />}
      {reg.characterDescription && <Detail label={t('admin.eventTickets.detailCharacterDescription')} value={reg.characterDescription} />}
      {reg.characterImageUrl && (
        <div>
          <span className="text-fg-muted text-[0.8rem] block mb-1">{t('admin.eventTickets.characterImageLabel')}</span>
          <img
            src={reg.characterImageUrl}
            alt=""
            onClick={() => showImage(reg.characterImageUrl!)}
            className="max-w-[150px] max-h-[150px] rounded object-cover border border-ac-line cursor-zoom-in"
          />
        </div>
      )}
      {reg.transferNote && <Detail label={t('admin.eventTickets.detailTransferredTo')} value={reg.transferNote} />}

      {/* Bewerbungen: je Bewerbung eine Karte, angenommen werden können mehrere, zugelassen höchstens eine */}
      {apps.length > 1 && (
        <p className="text-[0.82rem] font-semibold text-admin-muted">{t('admin.eventTickets.characterApplicationsCount', { count: apps.length })}</p>
      )}
      {apps.map((app, appIndex) => (
        <div key={app.id} className="p-4 rounded-lg border"
          style={{
            background: app.isAdmitted ? 'var(--ac-success-bg)' : app.status === 'Accepted' ? 'var(--ac-info-bg)' : app.status === 'Rejected' ? 'var(--ac-danger-bg)' : 'var(--ac-warning-bg)',
            borderColor: app.isAdmitted ? 'var(--ac-success-line)' : app.status === 'Accepted' ? 'var(--ac-info-line)' : app.status === 'Rejected' ? 'var(--ac-danger-deep)' : 'var(--ac-warning-line)',
          }}>
          <div className="flex flex-wrap justify-between items-center gap-3 mb-3">
            <span className="font-semibold text-[0.88rem] min-w-0 wrap-anywhere">
              {apps.length > 1 ? t('admin.eventTickets.applicationNumbered', { number: appIndex + 1 }) : t('admin.eventTickets.characterApplicationTitle')}
              {app.title ? ` · ${app.title}` : ''}
            </span>
            <span className="text-[0.75rem] text-admin-muted">
              {t(`admin.characterApplication.status.${applicationState(app)}`, { defaultValue: app.status })}
              {' · '}{new Date(app.createdAt).toLocaleDateString(uiLocale())}
              {app.characterType ? ` · ${app.characterType}` : ''}
            </span>
          </div>

          {app.reviewNote && (
            <p className="text-[0.82rem] text-admin-muted mb-3">{t('admin.eventTickets.noteLabel', { note: app.reviewNote })}</p>
          )}

          {app.imageUrls?.[0] && (
            <button onClick={() => showImage(app.imageUrls![0])}
              className="p-0 border-0 bg-transparent cursor-zoom-in block mb-3">
              <img src={app.imageUrls[0]} alt={t('admin.eventTickets.characterImageLabel')}
                className="w-[80px] h-[80px] object-cover rounded border border-admin-border hover:opacity-80 transition-opacity" />
            </button>
          )}

          <a href={`/admin/character-applications/${app.id}`}
            className="text-fg-info text-[0.82rem] underline block mb-3">
            {t('admin.eventTickets.viewFullApplication')}
          </a>

          {rights.canReviewApplication(reg.participantCategoryId) && (
            <ApplicationDecision app={app} otherAdmitted={!!admittedApp && admittedApp.id !== app.id}
              busy={review.isPending || admission.isPending}
              onDecide={(decision, options) => review.mutate({ appId: app.id, decision, ...options })}
              onAdmission={admitted => admission.mutate({ appId: app.id, admitted })} />
          )}
        </div>
      ))}
    </div>
  )
}
