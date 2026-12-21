import { useCallback, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import GroupCombobox from '../../components/GroupCombobox'
import { localize } from '../../utils/localize'
import { useContentText } from '../../i18n/content'
import { uiLocale } from '../../utils/format'
import { useDialogs } from '../../components/ui/DialogProvider'
import type { ApiError } from '../../types'
import { errorText } from '../../utils/errorText'

interface CharacterData {
  open: boolean
  // Warum gesperrt: inactive, ended, locked, notEnabled oder deadline
  reason?: string | null
  // Letzter Tag der Frist (YYYY-MM-DD)
  lastDay?: string | null
  event: { title: string; titleEn?: string | null }
  characterType?: string | null
  characterName?: string | null
  characterGroup?: string | null
  characterDescription?: string | null
  types?: { name: string; requiresApplication: boolean }[]
  required?: string[]
  /** Typ der zugelassenen Bewerbung, "" = ohne Typ */
  admittedTypes?: string[]
  /** Typen mit angenommener Bewerbung (zugelassen oder nicht), sie brauchen keine neue */
  acceptedTypes?: string[]
  version?: string
}

interface Form { characterType: string; characterName: string; characterGroup: string; characterDescription: string }

const inputCls = 'w-full px-3 py-[0.6rem] bg-bg border border-border rounded text-content text-sm box-border'
const inputStyle: React.CSSProperties = {
  width: '100%', padding: '0.6rem 0.75rem', background: 'var(--color-bg)', border: '1px solid var(--color-border)',
  borderRadius: 4, color: 'var(--color-content)', fontSize: '0.875rem', boxSizing: 'border-box', fontFamily: 'inherit',
}

const toForm = (d: CharacterData): Form => ({
  characterType: d.characterType ?? '',
  characterName: d.characterName ?? '',
  characterGroup: d.characterGroup ?? '',
  // Aus dem Anmeldeformular kommen Zeilenumbrüche als CRLF, Textfelder im Browser liefern LF
  characterDescription: (d.characterDescription ?? '').replace(/\r\n/g, '\n'),
})

// Charakterdaten im eigenen Ticket anpassen, wenn die Orga es freigeschaltet hat (Link unter "Meine Buchung" und in Infomails).
// Zugang wie dort über E-Mail-Adresse und Zugangscode.
export default function CharakterAnpassenPage() {
  const { t, i18n } = useTranslation()
  const { confirm } = useDialogs()
  const tc = useContentText()   // Charaktertyp-Namen nur in der Anzeige übersetzen; gespeichert wird der Ausgangsname
  const [params] = useSearchParams()
  const email = params.get('email') ?? ''
  const code = params.get('code') ?? ''
  const ticketUrl = email && code ? `/meine-buchung?email=${encodeURIComponent(email)}&code=${encodeURIComponent(code)}` : '/meine-buchung'

  const [data, setData] = useState<CharacterData | null>(null)
  const [form, setForm] = useState<Form | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [result, setResult] = useState<{ ok: boolean; text: string } | null>(null)
  const [needsApplication, setNeedsApplication] = useState(false)

  const { data: groups = [] } = useQuery({
    queryKey: ['groups'],
    queryFn: () => apiClient.get<string[]>('/groups').then(r => r.data),
    enabled: data?.open === true,
  })

  const load = useCallback(async () => {
    if (!email || !code) return
    try {
      const { data: loaded } = await apiClient.get<CharacterData>('/ticket-portal/my-booking/character', { params: { email, code } })
      setData(loaded)
      setForm(loaded.open ? toForm(loaded) : null)
      setLoadError(null)
    } catch (e: unknown) {
      const status = (e as ApiError).response?.status
      setLoadError(t(status === 404 ? 'public.myBooking.notFound' : 'public.editCharacter.loadFailed'))
    }
  }, [email, code, t])
  useEffect(() => { void load() }, [load])

  const day = (iso: string) => new Date(`${iso}T12:00:00`).toLocaleDateString(uiLocale())
  const set = (patch: Partial<Form>) => { setForm(f => f && { ...f, ...patch }); setResult(null) }
  const required = (key: string) => data?.required?.includes(key) ?? false
  const label = (key: keyof Form) => `${t(`public.registration.fields.${key}`)}${required(key) ? ' *' : ''}`

  const types = data?.types ?? []
  // Ein Typ, der nicht mehr angeboten wird, bleibt wählbar, solange er eingetragen ist
  const typeOptions = data?.characterType && types.length > 0 && !types.some(o => o.name === data.characterType)
    ? [{ name: data.characterType, requiresApplication: false }, ...types] : types
  const typeChanged = !!form && form.characterType !== (data?.characterType ?? '')
  // Zulassungen, die mit dem gewählten Typ entfallen (wie CharacterEditing.SetTypeAsync auf dem Server)
  const lostTypes = typeChanged ? (data?.admittedTypes ?? []).filter(a => a !== form.characterType) : []
  const losesAdmission = lostTypes.length > 0
  const lostText = (key: 'losesAdmission' | 'confirmLosesAdmission') => {
    const type = lostTypes.find(Boolean)
    return type ? t(`public.editCharacter.${key}`, { type: tc(type) }) : t(`public.editCharacter.${key}NoType`)
  }
  const chosenNeedsApplication = typeChanged && !data?.acceptedTypes?.includes(form.characterType)
    && types.some(o => o.name === form.characterType && o.requiresApplication)
  const dirty = !!data && !!form && JSON.stringify(form) !== JSON.stringify(toForm(data))

  async function save(e: React.FormEvent) {
    e.preventDefault()
    if (!form || !data || saving) return
    if (losesAdmission && !(await confirm({ message: lostText('confirmLosesAdmission'), danger: true }))) return
    setSaving(true)
    setResult(null)
    try {
      const res = await apiClient.put<{ changed: boolean; needsApplication: boolean }>('/ticket-portal/my-booking/character',
        { email, code, ...form, version: data.version })
      setNeedsApplication(res.data.needsApplication)
      await load()
      setResult({ ok: true, text: t('public.editCharacter.saved') })
    } catch (err: unknown) {
      const resp = (err as ApiError).response
      if (resp?.data?.code === 'changed' || resp?.data?.code === 'closed') await load()
      setResult({
        ok: false,
        text: resp?.data?.code === 'changed' ? t('public.editCharacter.changedMeanwhile')
          : resp?.data?.code === 'closed' ? t('public.editCharacter.closed.generic')
          : resp?.status === 429 ? t('public.editCharacter.tooMany')
          : errorText(err) ?? t('public.editCharacter.saveFailed'),
      })
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="max-w-[620px] mx-auto mt-16 px-6 pb-16">
      <Link to={ticketUrl} className="text-muted text-sm">← {t('public.editCharacter.backToTicket')}</Link>
      <h1 className="font-heading mt-3 mb-1 text-[length:clamp(1.6rem,4vw,2.2rem)]!">{t('public.editCharacter.title')}</h1>
      {data && <p className="text-muted mb-8">{localize(i18n.language, data.event.title, data.event.titleEn)}</p>}

      {(!email || !code) && <p className="text-content mt-6">{t('public.editCharacter.needAccess')}</p>}
      {loadError && <p className="text-[#f66] mt-6">{loadError}</p>}
      {!data && !loadError && email && code && <p className="text-muted mt-6">{t('public.loading')}</p>}

      {data && !data.open && (
        <p className="p-4 rounded-lg border border-border bg-surface text-content" data-testid="character-closed">
          {data.reason === 'deadline' && data.lastDay
            ? t('public.editCharacter.closed.deadline', { date: day(data.lastDay) })
            : t(`public.editCharacter.closed.${data.reason}`, { defaultValue: t('public.editCharacter.closed.generic') })}
        </p>
      )}

      {data?.open && form && (
        <form onSubmit={save} className="bg-surface rounded-[10px] p-6 border border-border flex flex-col gap-4" data-testid="character-form">
          <p className="text-sm text-muted m-0">
            {data.lastDay ? t('public.editCharacter.introUntil', { date: day(data.lastDay) }) : t('public.editCharacter.intro')}
          </p>

          {typeOptions.length > 0 && (
            <label className="block">
              <span className="text-[0.85rem] text-muted block mb-[0.35rem]">{label('characterType')}</span>
              <select value={form.characterType} required={required('characterType')} className={inputCls} data-testid="character-type"
                onChange={e => set({ characterType: e.target.value })}>
                <option value="">{t('public.editCharacter.noType')}</option>
                {typeOptions.map(o => (
                  <option key={o.name} value={o.name}>
                    {o.requiresApplication ? t('public.editCharacter.typeWithApplication', { type: tc(o.name) }) : tc(o.name)}
                  </option>
                ))}
              </select>
            </label>
          )}
          {losesAdmission && (
            <p className="m-0 p-3 rounded border border-[#e0c080] bg-[#fffbe6] text-[#5a4000] text-sm" data-testid="loses-acceptance">
              {lostText('losesAdmission')}
            </p>
          )}
          {chosenNeedsApplication && <p className="m-0 text-sm text-muted">{t('public.editCharacter.applicationHint')}</p>}

          <label className="block">
            <span className="text-[0.85rem] text-muted block mb-[0.35rem]">{label('characterName')}</span>
            <input value={form.characterName} required={required('characterName')} maxLength={Math.max(200, data.characterName?.length ?? 0)}
              className={inputCls} data-testid="character-name" onChange={e => set({ characterName: e.target.value })} />
          </label>

          <div>
            <span className="text-[0.85rem] text-muted block mb-[0.35rem]">{label('characterGroup')}</span>
            <GroupCombobox value={form.characterGroup} groups={groups} style={inputStyle} maxLength={Math.max(120, data.characterGroup?.length ?? 0)}
              ariaLabel={t('public.registration.fields.characterGroup')} onChange={v => set({ characterGroup: v })} />
          </div>

          <label className="block">
            <span className="text-[0.85rem] text-muted block mb-[0.35rem]">{label('characterDescription')}</span>
            <textarea value={form.characterDescription} required={required('characterDescription')} rows={8}
              maxLength={Math.max(20000, data.characterDescription?.length ?? 0)}
              className={`${inputCls} resize-y`} data-testid="character-description" onChange={e => set({ characterDescription: e.target.value })} />
          </label>

          <div className="flex flex-wrap items-center gap-3">
            <button type="submit" disabled={saving || !dirty}
              className="px-6 py-3 bg-red text-white border-0 rounded text-base font-bold cursor-pointer disabled:opacity-60 disabled:cursor-default">
              {saving ? t('public.account.saving') : t('public.account.save')}
            </button>
          </div>
        </form>
      )}

      {result && (
        <p role="status" data-testid="character-result" className={`mt-4 px-4 py-3 rounded border ${result.ok
          ? 'bg-[#f0faf0] border-[#7abf7a] text-[#1a6b1a]' : 'bg-[#fff0f0] border-[#e0a0a0] text-[#a01010]'}`}>
          {result.text}
        </p>
      )}
      {needsApplication && (
        <div className="mt-4">
          <p className="text-sm text-content mb-2">{t('public.editCharacter.needsApplication')}</p>
          <Link to={`/bewerbung?email=${encodeURIComponent(email)}&code=${encodeURIComponent(code)}`}
            className="inline-block px-4 py-2 bg-[#a06000] rounded text-white text-sm font-semibold no-underline">
            {t('public.myBooking.applicationSubmit')}
          </Link>
        </div>
      )}
    </div>
  )
}
