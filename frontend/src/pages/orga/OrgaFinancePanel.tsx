import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useIsMobile } from '../../hooks/useIsMobile'
import { useMoney, type FinanceTotals } from './orgaApi'
import { Modal, apiError, ghostBtn, inputCls, inputStyle, primaryBtn } from './OrgaDialogs'
import { uiLocale } from '../../utils/format'

type Kind = 'expense' | 'income'

interface Category { id: string; name: string; kind: Kind; plannedAmount: number | null; sortOrder: number; actual: number }
interface EventIncome {
  eventId: string; title: string; registrations: number; expected: number; paid: number
  depositCollected: number; depositReturned: number; depositRetained: number; depositHeld: number
}
interface Entry {
  id: string; kind: Kind; date: string; amount: number; description: string; counterparty: string | null
  categoryId: string | null; categoryName: string | null; receiptFileName: string | null; hasReceipt: boolean
}
interface FinanceData { categories: Category[]; registrationIncome: EventIncome[]; totals: FinanceTotals; entries: Entry[] }

const card = { background: 'var(--at-surface)', border: '1px solid var(--at-border)' }
const muted = { color: 'var(--at-muted)' }
// Kleine Symbol-Knöpfe (✎ ✕ 📎): am Handy größere Tippfläche
const iconBtn = 'bg-transparent border-0 cursor-pointer text-xs max-md:text-base max-md:px-2 max-md:py-1'

// Finanzen eines Themenbereichs der Art "finance": Kennzahlen, Budget-Kategorien (Plan/Ist),
// Einnahmen aus Anmeldungen der zugeordneten Veranstaltungen (live), Buchungen mit Beleg, CSV.
export default function OrgaFinancePanel({ areaId }: { areaId: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const money = useMoney()
  const isMobile = useIsMobile()
  const [catDialog, setCatDialog] = useState<Category | 'new' | null>(null)
  const [entryDialog, setEntryDialog] = useState<Entry | Kind | null>(null)
  const [kindFilter, setKindFilter] = useState<'all' | Kind>('all')

  const { data, isLoading } = useQuery({
    queryKey: ['orga-finance', areaId],
    queryFn: () => apiClient.get<FinanceData>(`/orga/finance/${areaId}`).then(r => r.data),
  })
  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['orga-finance', areaId] })
    qc.invalidateQueries({ queryKey: ['orga-dashboard'] })
  }
  const deleteEntry = useMutation({ mutationFn: (id: string) => apiClient.delete(`/orga/finance/${areaId}/entries/${id}`), onSuccess: refresh })
  const deleteCategory = useMutation({ mutationFn: (id: string) => apiClient.delete(`/orga/finance/${areaId}/categories/${id}`), onSuccess: refresh })

  async function download(url: string, fallbackName: string) {
    const res = await apiClient.get(url, { responseType: 'blob' })
    const disposition = String(res.headers['content-disposition'] ?? '')
    const match = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(disposition)
    const name = match ? decodeURIComponent(match[1] ?? match[2]) : fallbackName
    const href = URL.createObjectURL(res.data as Blob)
    const a = document.createElement('a'); a.href = href; a.download = name; a.click()
    setTimeout(() => URL.revokeObjectURL(href), 60_000)
  }

  if (isLoading || !data) return <p style={muted}>{t('orga.loading')}</p>
  const { totals } = data
  const openRegistrations = Math.max(0, totals.registrationExpected - totals.registrationPaid)
  const entries = data.entries.filter(e => kindFilter === 'all' || e.kind === kindFilter)

  return (
    <div className="flex flex-col gap-5 mb-6">
      {/* Kennzahlen */}
      <div className="grid gap-3 grid-cols-2 lg:grid-cols-4">
        <Kpi label={t('orga.finance.balance')} value={money(totals.balance)} tone={totals.balance < 0 ? 'neg' : 'pos'}
          sub={t('orga.finance.expectedBalance', { value: money(totals.expectedBalance) })} />
        <Kpi label={t('orga.finance.income')} value={money(totals.actualIncome)}
          sub={t('orga.finance.incomeSplit', { registrations: money(totals.registrationPaid), other: money(totals.otherIncome) })} />
        <Kpi label={t('orga.finance.expenses')} value={money(totals.expense)}
          sub={totals.plannedExpense > 0 ? t('orga.finance.ofPlanned', { value: money(totals.plannedExpense) }) : undefined} />
        <Kpi label={t('orga.finance.openRegistrations')} value={money(openRegistrations)}
          sub={t('orga.finance.expectedRegistrations', { value: money(totals.registrationExpected) })} />
      </div>

      {/* Budget-Kategorien */}
      <section className="rounded-lg p-4" style={card}>
        <div className="flex items-center gap-2 mb-3 flex-wrap">
          <h2 className="m-0 text-[1.05rem]">{t('orga.finance.budget')}</h2>
          <button onClick={() => setCatDialog('new')} className="ml-auto px-3 py-1 rounded text-sm cursor-pointer bg-transparent"
            style={{ border: '1px solid var(--at-border)', color: 'var(--at-text)' }}>+ {t('orga.finance.newCategory')}</button>
        </div>
        {data.categories.length === 0 ? (
          <p className="text-sm m-0" style={muted}>{t('orga.finance.noCategories')}</p>
        ) : (
          <div className="flex flex-col gap-2">
            {(['expense', 'income'] as Kind[]).map(kind => {
              const cats = data.categories.filter(c => c.kind === kind)
              if (cats.length === 0) return null
              return (
                <div key={kind} className="flex flex-col gap-2">
                  <span className="text-xs uppercase tracking-wider" style={muted}>{t(`orga.finance.kind_${kind}_plural`)}</span>
                  {cats.map(c => {
                    const planned = c.plannedAmount ?? 0
                    const pct = planned > 0 ? Math.min(100, Math.round((c.actual / planned) * 100)) : 0
                    const over = planned > 0 && c.actual > planned
                    return (
                      // Handy: Raster mit Name + Knöpfen oben, Balken + Betrag darunter
                      <div key={c.id} className="flex items-center gap-3 flex-wrap max-md:grid max-md:grid-cols-[minmax(0,1fr)_auto] max-md:gap-x-3 max-md:gap-y-1">
                        <span className="text-sm w-[180px] truncate max-md:w-auto max-md:order-1" title={c.name}>{c.name}</span>
                        <div className="flex-1 min-w-[140px] h-2 rounded-full overflow-hidden max-md:min-w-0 max-md:order-3" style={{ background: 'var(--at-surface2)' }}>
                          <div className="h-full" style={{ width: `${planned > 0 ? pct : 0}%`, background: over ? '#d9534f' : kind === 'income' ? '#3fa66b' : 'var(--at-accent)' }} />
                        </div>
                        <span className="text-sm whitespace-nowrap max-md:order-4 max-md:text-right" style={{ color: over ? 'var(--acf-ee6666,#ee6666)' : 'var(--at-text)' }}>
                          {money(c.actual)}{planned > 0 && <span style={muted}> / {money(planned)}</span>}
                        </span>
                        <span className="flex gap-1 max-md:order-2 max-md:justify-end">
                          <button title={t('orga.edit')} onClick={() => setCatDialog(c)} className={iconBtn} style={muted}>✎</button>
                          <button title={t('orga.delete')} onClick={() => { if (confirm(t('orga.finance.deleteCategoryConfirm', { name: c.name }))) deleteCategory.mutate(c.id) }}
                            className={`${iconBtn} text-[color:var(--acf-ee6666,#ee6666)]`}>✕</button>
                        </span>
                      </div>
                    )
                  })}
                </div>
              )
            })}
          </div>
        )}
      </section>

      {/* Einnahmen aus Anmeldungen */}
      <section className="rounded-lg p-4" style={card}>
        <h2 className="m-0 mb-1 text-[1.05rem]">{t('orga.finance.registrationIncome')}</h2>
        <p className="text-xs mt-0 mb-3" style={muted}>{t('orga.finance.registrationIncomeHint')}</p>
        {data.registrationIncome.length === 0 ? (
          <p className="text-sm m-0" style={muted}>{t('orga.finance.noEvents')}</p>
        ) : isMobile ? (
          <div className="flex flex-col gap-2">
            {data.registrationIncome.map(r => (
              <div key={r.eventId} className="rounded p-3 flex flex-col gap-2" style={{ background: 'var(--at-surface2)', border: '1px solid var(--at-border)' }}>
                <div className="flex items-baseline gap-2">
                  <span className="font-semibold flex-1 min-w-0 break-words">{r.title}</span>
                  <span className="text-xs whitespace-nowrap" style={muted}>{r.registrations} {t('orga.finance.registrations')}</span>
                </div>
                <div className="grid grid-cols-3 gap-2 text-sm">
                  {[
                    { label: t('orga.finance.expected'), value: r.expected },
                    { label: t('orga.finance.paid'), value: r.paid },
                    { label: t('orga.finance.open'), value: Math.max(0, r.expected - r.paid) },
                  ].map(k => (
                    <div key={k.label} className="min-w-0">
                      <div className="text-[0.7rem]" style={muted}>{k.label}</div>
                      <div className="font-semibold break-words">{money(k.value)}</div>
                    </div>
                  ))}
                </div>
                {r.depositCollected > 0 && (
                  <div className="text-xs" style={muted}>
                    {t('orga.finance.depositLine', {
                      collected: money(r.depositCollected), returned: money(r.depositReturned),
                      retained: money(r.depositRetained), held: money(r.depositHeld),
                    })}
                  </div>
                )}
              </div>
            ))}
          </div>
        ) : (
          <table className="w-full text-sm border-collapse">
            <thead>
              <tr style={muted}>
                <th className="text-left font-normal py-1">{t('orga.finance.event')}</th>
                <th className="text-right font-normal py-1">{t('orga.finance.registrations')}</th>
                <th className="text-right font-normal py-1">{t('orga.finance.expected')}</th>
                <th className="text-right font-normal py-1">{t('orga.finance.paid')}</th>
                <th className="text-right font-normal py-1">{t('orga.finance.open')}</th>
              </tr>
            </thead>
            <tbody>
              {data.registrationIncome.map(r => (
                <tr key={r.eventId} style={{ borderTop: '1px solid var(--at-border)' }}>
                  <td className="py-1">
                    {r.title}
                    {r.depositCollected > 0 && (
                      <div className="text-xs" style={muted}>
                        {t('orga.finance.depositLine', {
                          collected: money(r.depositCollected), returned: money(r.depositReturned),
                          retained: money(r.depositRetained), held: money(r.depositHeld),
                        })}
                      </div>
                    )}
                  </td>
                  <td className="py-1 text-right">{r.registrations}</td>
                  <td className="py-1 text-right">{money(r.expected)}</td>
                  <td className="py-1 text-right">{money(r.paid)}</td>
                  <td className="py-1 text-right">{money(Math.max(0, r.expected - r.paid))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      {/* Buchungen */}
      <section className="rounded-lg p-4" style={card}>
        <div className="flex items-center gap-2 mb-3 flex-wrap">
          <h2 className="m-0 text-[1.05rem]">{t('orga.finance.entries')}</h2>
          <select value={kindFilter} onChange={e => setKindFilter(e.target.value as 'all' | Kind)} className="px-2 py-1 rounded text-sm" style={inputStyle}>
            <option value="all">{t('orga.finance.filterAll')}</option>
            <option value="expense">{t('orga.finance.kind_expense_plural')}</option>
            <option value="income">{t('orga.finance.kind_income_plural')}</option>
          </select>
          <div className="ml-auto flex gap-2 flex-wrap">
            <button onClick={() => setEntryDialog('expense')} className={primaryBtn} style={{ background: '#c8443c' }}>− {t('orga.finance.newExpense')}</button>
            <button onClick={() => setEntryDialog('income')} className={primaryBtn} style={{ background: '#3fa66b' }}>+ {t('orga.finance.newIncome')}</button>
            <button onClick={() => download(`/orga/finance/${areaId}/export.csv`, t('orga.finance.fileCsv'))} className={ghostBtn}
              style={{ border: '1px solid var(--at-border)', color: 'var(--at-text)' }}>{t('orga.finance.csvExport')}</button>
          </div>
        </div>
        {entries.length === 0 ? (
          <p className="text-sm m-0" style={muted}>{t('orga.finance.noEntries')}</p>
        ) : isMobile ? (
          <div className="flex flex-col">
            {entries.map(e => (
              <div key={e.id} className="py-2 flex flex-col gap-1" style={{ borderTop: '1px solid var(--at-border)' }}>
                <div className="flex items-start gap-2">
                  <span className="flex-1 min-w-0 text-sm font-semibold break-words">{e.description}</span>
                  <span className="text-sm font-semibold whitespace-nowrap" style={{ color: e.kind === 'expense' ? 'var(--acf-ee6666,#ee6666)' : 'var(--acf-44cc44,#44cc44)' }}>
                    {money(e.kind === 'expense' ? -e.amount : e.amount, true)}
                  </span>
                </div>
                <div className="flex items-center gap-2">
                  <span className="flex-1 min-w-0 text-xs break-words" style={muted}>
                    {new Date(e.date).toLocaleDateString(uiLocale(), { timeZone: 'UTC' })}
                    {e.categoryName && ` · ${e.categoryName}`}
                    {e.counterparty && ` · ${e.counterparty}`}
                  </span>
                  <span className="flex whitespace-nowrap">
                    {e.hasReceipt && (
                      <button title={e.receiptFileName ?? t('orga.finance.receipt')} aria-label={t('orga.finance.receipt')}
                        onClick={() => download(`/orga/finance/${areaId}/entries/${e.id}/receipt`, e.receiptFileName ?? t('orga.finance.fileReceipt'))}
                        className={iconBtn} style={muted}>📎</button>
                    )}
                    <button title={t('orga.edit')} aria-label={t('orga.edit')} onClick={() => setEntryDialog(e)} className={iconBtn} style={muted}>✎</button>
                    <button title={t('orga.delete')} aria-label={t('orga.delete')}
                      onClick={() => { if (confirm(t('orga.finance.deleteEntryConfirm', { name: e.description }))) deleteEntry.mutate(e.id) }}
                      className={`${iconBtn} text-[color:var(--acf-ee6666,#ee6666)]`}>✕</button>
                  </span>
                </div>
              </div>
            ))}
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm border-collapse">
              <thead>
                <tr style={muted}>
                  <th className="text-left font-normal py-1 pr-2">{t('orga.finance.date')}</th>
                  <th className="text-left font-normal py-1 pr-2">{t('orga.finance.description')}</th>
                  <th className="text-left font-normal py-1 pr-2">{t('orga.finance.category')}</th>
                  <th className="text-right font-normal py-1 pr-2">{t('orga.finance.amount')}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {entries.map(e => (
                  <tr key={e.id} style={{ borderTop: '1px solid var(--at-border)' }}>
                    <td className="py-1 pr-2 whitespace-nowrap">{new Date(e.date).toLocaleDateString(uiLocale(), { timeZone: 'UTC' })}</td>
                    <td className="py-1 pr-2">
                      {e.description}
                      {e.counterparty && <span style={muted}> · {e.counterparty}</span>}
                    </td>
                    <td className="py-1 pr-2" style={muted}>{e.categoryName ?? '—'}</td>
                    <td className="py-1 pr-2 text-right whitespace-nowrap" style={{ color: e.kind === 'expense' ? 'var(--acf-ee6666,#ee6666)' : 'var(--acf-44cc44,#44cc44)' }}>
                      {money(e.kind === 'expense' ? -e.amount : e.amount, true)}
                    </td>
                    <td className="py-1 whitespace-nowrap text-right">
                      {e.hasReceipt && (
                        <button title={e.receiptFileName ?? t('orga.finance.receipt')} onClick={() => download(`/orga/finance/${areaId}/entries/${e.id}/receipt`, e.receiptFileName ?? t('orga.finance.fileReceipt'))}
                          className="bg-transparent border-0 cursor-pointer text-xs" style={muted}>📎</button>
                      )}
                      <button title={t('orga.edit')} onClick={() => setEntryDialog(e)} className="bg-transparent border-0 cursor-pointer text-xs" style={muted}>✎</button>
                      <button title={t('orga.delete')} onClick={() => { if (confirm(t('orga.finance.deleteEntryConfirm', { name: e.description }))) deleteEntry.mutate(e.id) }}
                        className="bg-transparent border-0 cursor-pointer text-xs text-[color:var(--acf-ee6666,#ee6666)]">✕</button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {catDialog && (
        <CategoryDialog areaId={areaId} category={catDialog === 'new' ? null : catDialog}
          onClose={() => setCatDialog(null)} onSaved={() => { setCatDialog(null); refresh() }} />
      )}
      {entryDialog && (
        <EntryDialog areaId={areaId} categories={data.categories}
          entry={typeof entryDialog === 'string' ? null : entryDialog}
          initialKind={typeof entryDialog === 'string' ? entryDialog : entryDialog.kind}
          onClose={() => setEntryDialog(null)} onSaved={() => { setEntryDialog(null); refresh() }} />
      )}
    </div>
  )
}

function Kpi({ label, value, sub, tone }: { label: string; value: string; sub?: string; tone?: 'pos' | 'neg' }) {
  return (
    <div className="rounded-lg p-3" style={card}>
      <div className="text-xs" style={muted}>{label}</div>
      <div className="text-[1.3rem] font-semibold" style={{ color: tone === 'neg' ? 'var(--acf-ee6666,#ee6666)' : tone === 'pos' ? 'var(--acf-44cc44,#44cc44)' : 'var(--at-text)' }}>{value}</div>
      {sub && <div className="text-xs" style={muted}>{sub}</div>}
    </div>
  )
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="flex flex-col gap-1">
      <span className="text-xs" style={muted}>{label}</span>
      {children}
    </label>
  )
}

function KindToggle({ value, onChange }: { value: Kind; onChange: (k: Kind) => void }) {
  const { t } = useTranslation()
  return (
    <div className="flex gap-2">
      {(['expense', 'income'] as Kind[]).map(k => (
        <button key={k} type="button" onClick={() => onChange(k)} className="flex-1 px-3 py-2 rounded text-sm cursor-pointer"
          style={{ border: `1px solid ${value === k ? (k === 'expense' ? 'var(--ac-c8443c,#c8443c)' : 'var(--ac-3fa66b,#3fa66b)') : 'var(--at-border)'}`, background: value === k ? 'var(--at-surface2)' : 'transparent', color: 'var(--at-text)' }}>
          {t(`orga.finance.kind_${k}`)}
        </button>
      ))}
    </div>
  )
}

function CategoryDialog({ areaId, category, onClose, onSaved }: { areaId: string; category: Category | null; onClose: () => void; onSaved: () => void }) {
  const { t } = useTranslation()
  const [name, setName] = useState(category?.name ?? '')
  const [kind, setKind] = useState<Kind>(category?.kind ?? 'expense')
  const [planned, setPlanned] = useState(category?.plannedAmount != null ? String(category.plannedAmount) : '')
  const [error, setError] = useState<string | null>(null)
  const save = useMutation({
    mutationFn: () => {
      const body = { name, kind, plannedAmount: planned.trim() ? Number(planned.replace(',', '.')) : null, sortOrder: category?.sortOrder }
      return category
        ? apiClient.put(`/orga/finance/${areaId}/categories/${category.id}`, body)
        : apiClient.post(`/orga/finance/${areaId}/categories`, body)
    },
    onSuccess: onSaved,
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })
  return (
    <Modal title={category ? t('orga.finance.editCategory') : t('orga.finance.newCategory')} onClose={onClose}>
      <KindToggle value={kind} onChange={setKind} />
      <Field label={t('orga.finance.categoryName')}>
        <input autoFocus value={name} onChange={e => setName(e.target.value)} placeholder={t('orga.finance.categoryPlaceholder')} className={inputCls} style={inputStyle} />
      </Field>
      <Field label={t('orga.finance.planned')}>
        <input inputMode="decimal" value={planned} onChange={e => setPlanned(e.target.value)} placeholder="500" className={inputCls} style={inputStyle} />
      </Field>
      {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)] m-0">{error}</p>}
      <div className="flex gap-2 justify-end">
        <button onClick={onClose} className={ghostBtn} style={{ border: '1px solid var(--at-border)', color: 'var(--at-muted)' }}>{t('orga.cancel')}</button>
        <button onClick={() => save.mutate()} disabled={!name.trim() || save.isPending} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>{t('orga.save')}</button>
      </div>
    </Modal>
  )
}

function EntryDialog({ areaId, categories, entry, initialKind, onClose, onSaved }: {
  areaId: string; categories: Category[]; entry: Entry | null; initialKind: Kind; onClose: () => void; onSaved: () => void
}) {
  const { t } = useTranslation()
  const [kind, setKind] = useState<Kind>(initialKind)
  const [date, setDate] = useState((entry?.date ?? new Date().toISOString()).slice(0, 10))
  const [amount, setAmount] = useState(entry ? String(entry.amount) : '')
  const [description, setDescription] = useState(entry?.description ?? '')
  const [counterparty, setCounterparty] = useState(entry?.counterparty ?? '')
  const [categoryId, setCategoryId] = useState(entry?.categoryId ?? '')
  const [receipt, setReceipt] = useState<File | null>(null)
  const [removeReceipt, setRemoveReceipt] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const kindCategories = categories.filter(c => c.kind === kind)

  const save = useMutation({
    mutationFn: () => {
      const data = new FormData()
      data.append('kind', kind)
      data.append('date', date)
      data.append('amount', amount.replace(',', '.'))
      data.append('description', description)
      if (counterparty.trim()) data.append('counterparty', counterparty.trim())
      if (categoryId && kindCategories.some(c => c.id === categoryId)) data.append('categoryId', categoryId)
      if (receipt) data.append('receipt', receipt)
      if (removeReceipt) data.append('removeReceipt', 'true')
      const cfg = { headers: { 'Content-Type': 'multipart/form-data' } }
      return entry
        ? apiClient.put(`/orga/finance/${areaId}/entries/${entry.id}`, data, cfg)
        : apiClient.post(`/orga/finance/${areaId}/entries`, data, cfg)
    },
    onSuccess: onSaved,
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })

  return (
    <Modal title={entry ? t('orga.finance.editEntry') : t(kind === 'expense' ? 'orga.finance.newExpense' : 'orga.finance.newIncome')} onClose={onClose}>
      <KindToggle value={kind} onChange={setKind} />
      <div className="grid grid-cols-2 gap-3">
        <Field label={t('orga.finance.date')}>
          <input type="date" value={date} onChange={e => setDate(e.target.value)} className={inputCls} style={inputStyle} />
        </Field>
        <Field label={t('orga.finance.amountEur')}>
          <input autoFocus inputMode="decimal" value={amount} onChange={e => setAmount(e.target.value)} placeholder="49,90" className={inputCls} style={inputStyle} />
        </Field>
      </div>
      <Field label={t('orga.finance.description')}>
        <input value={description} onChange={e => setDescription(e.target.value)} placeholder={t('orga.finance.descriptionPlaceholder')} className={inputCls} style={inputStyle} />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label={t('orga.finance.counterparty')}>
          <input value={counterparty} onChange={e => setCounterparty(e.target.value)} className={inputCls} style={inputStyle} />
        </Field>
        <Field label={t('orga.finance.category')}>
          <select value={categoryId} onChange={e => setCategoryId(e.target.value)} className={inputCls} style={inputStyle}>
            <option value="">—</option>
            {kindCategories.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
        </Field>
      </div>
      <Field label={t('orga.finance.receipt')}>
        {entry?.hasReceipt && !receipt && !removeReceipt ? (
          <span className="text-sm flex items-center gap-2">📎 {entry.receiptFileName}
            <button type="button" onClick={() => setRemoveReceipt(true)} className="bg-transparent border-0 cursor-pointer text-xs text-[color:var(--acf-ee6666,#ee6666)]">{t('orga.finance.removeReceipt')}</button>
          </span>
        ) : (
          <input type="file" accept=".pdf,.jpg,.jpeg,.png,.webp,.gif,.heic,image/*" onChange={e => setReceipt(e.target.files?.[0] ?? null)} className="text-sm" />
        )}
      </Field>
      {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)] m-0">{error}</p>}
      <div className="flex gap-2 justify-end">
        <button onClick={onClose} className={ghostBtn} style={{ border: '1px solid var(--at-border)', color: 'var(--at-muted)' }}>{t('orga.cancel')}</button>
        <button onClick={() => save.mutate()} disabled={!amount.trim() || !description.trim() || !date || save.isPending} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
          {t('orga.save')}
        </button>
      </div>
    </Modal>
  )
}
