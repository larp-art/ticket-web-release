import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { roleLabel } from '../../utils/roleLabel'
import { useContentText } from '../../i18n/content'
import { Translatable } from '../../components/admin/LocalizedField'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { newKey } from './eventDraft'
import { Check, Money, PerCategoryModal, PerCategorySummary, Radio } from './CheckInSection'
import type { DiscountOptionRow } from '../../types'
import { euro } from '../../utils/money'

// Beträge je Ticketart hängen am _key der Ticketart (bei gespeicherten = ID), damit auch gerade angelegte Ticketarten
// einen Betrag bekommen können (siehe toDiscountPayload).

// So liefert GET /admin/events/{id} eine Rabattoption (Entity)
export interface DiscountOptionEntity {
  id: string
  label: string
  amount?: number | null
  perCategory: boolean
  categoryAmountsJson?: string | null
  requiresReason: boolean
  requiresLogin: boolean
  allowedRolesJson?: string | null
  code?: string | null
  maxRedemptions?: number | null
  codeValidUntil?: string | null
  sortOrder: number
}

export interface DiscountCategory { id?: string; _key?: string; name: string }

const parse = <T,>(json: string | null | undefined, fallback: T): T => {
  if (!json) return fallback
  try { return (JSON.parse(json) as T) ?? fallback } catch { return fallback }
}

export function toDiscountRows(options: DiscountOptionEntity[] | undefined): DiscountOptionRow[] {
  return [...(options ?? [])].sort((a, b) => a.sortOrder - b.sortOrder).map(o => ({
    id: o.id, _key: o.id, label: o.label ?? '', amount: o.amount ?? undefined, perCategory: o.perCategory,
    categoryAmounts: parse<Record<string, number>>(o.categoryAmountsJson, {}),
    requiresReason: o.requiresReason, requiresLogin: o.requiresLogin, allowedRoles: parse<string[]>(o.allowedRolesJson, []),
    code: o.code ?? undefined, maxRedemptions: o.maxRedemptions ?? undefined, codeValidUntil: o.codeValidUntil?.slice(0, 10) || undefined,
  }))
}

// Für PUT /admin/events/{id}: Beträge je Ticketart in der Reihenfolge der Ticketarten derselben Anfrage
export function toDiscountPayload(rows: DiscountOptionRow[], categories: DiscountCategory[]) {
  return rows.map(r => ({
    id: r.id ?? null, label: r.label, amount: r.amount ?? null, perCategory: r.perCategory,
    categoryAmounts: categories.map(c => r.categoryAmounts[c._key ?? c.id ?? ''] ?? null),
    requiresReason: r.requiresReason, requiresLogin: r.requiresLogin, allowedRoles: r.allowedRoles,
    // Grenzen nur mit Code (der Server verwirft sie sonst ohnehin)
    code: r.code?.trim() || null,
    maxRedemptions: r.code?.trim() ? r.maxRedemptions ?? null : null,
    codeValidUntil: r.code?.trim() ? r.codeValidUntil || null : null,
  }))
}

// Zufälliger Rabattcode: 8 Zeichen ohne leicht verwechselbare (0/O, 1/I/L)
const CODE_CHARS = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789'
function randomCode(length = 8) {
  const bytes = crypto.getRandomValues(new Uint8Array(length))
  return Array.from(bytes, b => CODE_CHARS[b % CODE_CHARS.length]).join('')
}

const emptyRow = (): DiscountOptionRow => ({
  _key: newKey(), label: '', perCategory: false, categoryAmounts: {}, requiresReason: false, requiresLogin: false, allowedRoles: [],
})

const inputCls = "block w-full px-[0.6rem] py-[0.5rem] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm box-border"
const euroOrDash = (v: number | null | undefined) => v != null && v > 0 ? euro(v) : '–'

// Rabattoptionen der Veranstaltung: beliebig viele, jede duplizierbar, Teilnehmende dürfen mehrere ankreuzen.
export function DiscountOptionsEditor({ rows, onChange, categories, canEdit, eventId }: {
  rows: DiscountOptionRow[]
  onChange: (rows: DiscountOptionRow[]) => void
  categories: DiscountCategory[]
  canEdit: boolean
  // Für "bisher eingelöst" (nur gespeicherte Veranstaltungen)
  eventId?: string
}) {
  const { t } = useTranslation()
  useContentText() // neu zeichnen, sobald Übersetzungen eigener Rollennamen eintreffen
  const tp = (key: string, o?: Record<string, unknown>) => t(`admin.paymentsConfig.${key}`, o)
  const [modalKey, setModalKey] = useState<string | null>(null)
  // Rollenliste aufgeklappt, auch solange noch keine Rolle gewählt ist
  const [rolesOpen, setRolesOpen] = useState<Record<string, boolean>>({})
  const { data: roles = [] } = useQuery({
    queryKey: ['discount-roles'],
    queryFn: () => apiClient.get<string[]>('/admin/events/discount-roles').then(r => r.data),
    staleTime: 300_000,
    enabled: rows.length > 0,
  })
  // Einlösungen je Option ({"<Options-Id>": Anzahl}), nur wenn eine Option einen Code hat
  const { data: redemptions = {} } = useQuery({
    queryKey: ['discount-redemptions', eventId],
    queryFn: () => apiClient.get<Record<string, number>>(`/admin/events/${eventId}/discount-redemptions`).then(r => r.data),
    enabled: !!eventId && rows.some(r => r.code?.trim()),
  })

  const update = (key: string, patch: Partial<DiscountOptionRow>) => onChange(rows.map(r => r._key === key ? { ...r, ...patch } : r))
  const remove = (key: string) => onChange(rows.filter(r => r._key !== key))
  const duplicate = (key: string) => {
    const i = rows.findIndex(r => r._key === key)
    if (i < 0) return
    const src = rows[i]
    const copy: DiscountOptionRow = {
      ...src, id: undefined, _key: newKey(), label: src.label ? tp('discountCopyLabel', { label: src.label }) : '',
      categoryAmounts: { ...src.categoryAmounts }, allowedRoles: [...src.allowedRoles], code: undefined,
    }
    onChange([...rows.slice(0, i + 1), copy, ...rows.slice(i + 1)])
  }
  const catKey = (c: DiscountCategory) => c._key ?? c.id ?? ''
  const modalRow = rows.find(r => r._key === modalKey)

  return (
    <div className="flex flex-col gap-3" data-testid="discount-options">
      {rows.length === 0 && <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] m-0">{tp('discountNone')}</p>}
      {rows.map((r, i) => {
        const showRoles = r.allowedRoles.length > 0 || rolesOpen[r._key]
        return (
          <div key={r._key} data-discount-option={i} className="rounded border border-[color:var(--ac-333333,#333333)] bg-[color:var(--ac-141414,#141414)] p-3 flex flex-col gap-2">
            <div className="flex items-start gap-2">
              <div className="flex-1 min-w-0">
                <Translatable source={r.label} inputClassName={inputCls} disabled={!canEdit}>
                  <input value={r.label} onChange={e => update(r._key, { label: e.target.value })} disabled={!canEdit}
                    placeholder={tp('discountLabelPlaceholder')} aria-label={tp('discountLabelAria', { n: i + 1 })} className={inputCls} />
                </Translatable>
              </div>
              {canEdit && (
                <>
                  <button type="button" onClick={() => duplicate(r._key)} title={tp('discountDuplicate')} aria-label={tp('discountDuplicate')}
                    className="shrink-0 px-2 py-[0.35rem] bg-[color:var(--ac-1e2a44,#1e2a44)] text-[color:var(--acf-99bbff,#99bbff)] border border-[color:var(--ac-334455,#334455)] rounded cursor-pointer text-[0.85rem]">⧉</button>
                  <button type="button" onClick={() => remove(r._key)} title={tp('discountRemove')} aria-label={tp('discountRemove')}
                    className="shrink-0 px-2 py-[0.35rem] bg-[color:var(--ac-442222,#442222)] text-[color:var(--acf-ff8888,#ff8888)] border border-[color:var(--ac-663333,#663333)] rounded cursor-pointer text-[0.85rem]">✕</button>
                </>
              )}
            </div>
            <div className="flex flex-col gap-1">
              <Radio checked={!r.perCategory} onChange={() => update(r._key, { perCategory: false })} disabled={!canEdit}>{tp('scopeAll')}</Radio>
              <Radio checked={r.perCategory} onChange={() => { update(r._key, { perCategory: true }); setModalKey(r._key) }} disabled={!canEdit}>{tp('scopePerCategory')}</Radio>
            </div>
            {r.perCategory ? (
              <PerCategorySummary
                rows={categories.filter(c => (r.categoryAmounts[catKey(c)] ?? 0) > 0).map(c => [c.name, euroOrDash(r.categoryAmounts[catKey(c)])] as [string, string])}
                empty={tp('noAmounts')} editLabel={tp('edit')} onEdit={canEdit ? () => setModalKey(r._key) : undefined} />
            ) : (
              <Money value={r.amount} onChange={v => update(r._key, { amount: v })} disabled={!canEdit} />
            )}
            <Check checked={r.requiresReason} onChange={v => update(r._key, { requiresReason: v })} disabled={!canEdit}>{tp('discountRequiresReason')}</Check>
            <Check checked={r.requiresLogin || r.allowedRoles.length > 0} onChange={v => update(r._key, { requiresLogin: v })}
              disabled={!canEdit || r.allowedRoles.length > 0}>{tp('discountRequiresLogin')}</Check>
            <Check checked={!!showRoles} disabled={!canEdit}
              onChange={v => { setRolesOpen(o => ({ ...o, [r._key]: v })); if (!v) update(r._key, { allowedRoles: [] }) }}>
              {tp('discountRolesOnly')}
            </Check>
            {showRoles && (
              <div className="pl-6 flex flex-col gap-1" data-discount-roles>
                {roles.length === 0 && <span className="text-[0.78rem] text-[color:var(--acf-666666,#666666)]">…</span>}
                {roles.map(role => (
                  <Check key={role} checked={r.allowedRoles.includes(role)} disabled={!canEdit}
                    onChange={v => update(r._key, { allowedRoles: v ? [...r.allowedRoles, role] : r.allowedRoles.filter(x => x !== role) })}>
                    {roleLabel(role, t)}
                  </Check>
                ))}
                <span className="text-[0.75rem] text-[color:var(--acf-666666,#666666)]">{tp('discountRolesHint')}</span>
              </div>
            )}
            <div className="flex flex-col gap-1 mt-1" data-discount-code>
              <span className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)]">{tp('discountCode')}</span>
              <div className="flex items-center gap-2">
                <input value={r.code ?? ''} onChange={e => update(r._key, { code: e.target.value.toUpperCase() })} disabled={!canEdit}
                  maxLength={64} placeholder={tp('discountCodePlaceholder')} aria-label={tp('discountCode')} className={`${inputCls} font-mono`} />
                {canEdit && (
                  <button type="button" onClick={() => update(r._key, { code: randomCode() })}
                    className="shrink-0 px-2 py-[0.35rem] bg-transparent text-[color:var(--acf-99bbff,#99bbff)] border border-[color:var(--ac-334455,#334455)] rounded cursor-pointer text-[0.8rem]">
                    {tp('discountCodeRandom')}
                  </button>
                )}
              </div>
              {r.code?.trim() && (
                <>
                  <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
                    <label className="flex items-center gap-2 text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)]">
                      {tp('discountCodeMax')}
                      <input type="number" min={0} step={1} value={r.maxRedemptions ?? ''} disabled={!canEdit} placeholder={tp('discountCodeUnlimited')}
                        onChange={e => update(r._key, { maxRedemptions: e.target.value === '' ? undefined : Math.max(0, Math.floor(+e.target.value)) })}
                        className={inputCls} style={{ width: 110 }} />
                    </label>
                    <label className="flex items-center gap-2 text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)]">
                      {tp('discountCodeValidUntil')}
                      <input type="date" value={r.codeValidUntil ?? ''} disabled={!canEdit}
                        onChange={e => update(r._key, { codeValidUntil: e.target.value || undefined })}
                        className={inputCls} style={{ width: 150 }} />
                    </label>
                  </div>
                  {r.id && (
                    <span className="text-[0.8rem] text-[color:var(--acf-aaaaaa,#aaaaaa)]" data-discount-redeemed>
                      {r.maxRedemptions != null
                        ? tp('discountCodeRedeemed', { count: redemptions[r.id] ?? 0, max: r.maxRedemptions })
                        : tp('discountCodeRedeemedUnlimited', { count: redemptions[r.id] ?? 0 })}
                    </span>
                  )}
                  <span className="text-[0.75rem] text-[color:var(--acf-666666,#666666)]">{tp('discountCodeHint')}</span>
                </>
              )}
            </div>
          </div>
        )
      })}
      {canEdit && (
        <button type="button" onClick={() => onChange([...rows, emptyRow()])}
          className="self-start px-3 py-[0.4rem] bg-transparent text-[color:var(--acf-99bbff,#99bbff)] border border-[color:var(--ac-334455,#334455)] rounded cursor-pointer text-[0.85rem]">
          + {tp('discountAdd')}
        </button>
      )}
      <p className="text-[0.78rem] text-[color:var(--acf-666666,#666666)] m-0">{tp('discountHint')}</p>

      {modalRow && (
        <PerCategoryModal title={modalRow.label || tp('discountTitle')} hint={tp('discountModalHint')} onClose={() => setModalKey(null)}>
          {categories.map(c => (
            <span key={catKey(c)} className="contents">
              <span className="text-[0.85rem] text-[color:var(--acf-cccccc,#cccccc)] truncate max-md:whitespace-normal max-md:break-words">{c.name || tp('unnamedCategory')}</span>
              <Money value={modalRow.categoryAmounts[catKey(c)]} disabled={!canEdit}
                onChange={v => {
                  const next = { ...modalRow.categoryAmounts }
                  if (v != null && v > 0) next[catKey(c)] = v; else delete next[catKey(c)]
                  update(modalRow._key, { categoryAmounts: next })
                }} />
            </span>
          ))}
        </PerCategoryModal>
      )}
    </div>
  )
}
