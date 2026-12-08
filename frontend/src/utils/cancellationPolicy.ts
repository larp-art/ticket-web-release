import { localeOf } from '../i18n/languages'
// Storno-Staffel wie im Backend (LarpArt.Application.CancellationPolicy): kostenfrei → gegen Gebühr → nur Übertragung →
// danach nur über die Orga. Hier nur für die Beispiel-Zeitleiste im Formular; maßgeblich rechnet der Server.

export type CancellationUnit = 'Days' | 'Weeks' | 'Months'
export interface CancellationLimit { value: number; unit: CancellationUnit }
export interface CancellationStage { enabled: boolean; afterPurchase?: CancellationLimit | null; beforeEvent?: CancellationLimit | null }
export interface CancellationPolicy {
  free: CancellationStage
  fee: CancellationStage
  transfer: CancellationStage
  feeType: 'Percent' | 'Fixed'
  feeValue: number
  shortNoticeGrace: boolean
  // Übernahme durch eine Ersatzperson muss die Orga bestätigen
  transferNeedsApproval: boolean
}
export type CancellationPhase = 'Free' | 'Fee' | 'Transfer'
export const STAGES: CancellationPhase[] = ['Free', 'Fee', 'Transfer']
export const stageKey = (p: CancellationPhase) => p === 'Free' ? 'free' : p === 'Fee' ? 'fee' : 'transfer'

// Farben der Stufen (Zeitleiste, Kennzeichen) — gleich in Formular, "Meine Buchung" und Ticketverwaltung
export const PHASE_COLORS: Record<CancellationPhase | 'Closed', string> = {
  Free: '#2e7d32', Fee: '#c77700', Transfer: '#1f6fb5', Closed: '#777777',
}

// Vorschlag für eine neue Staffel: 14 Tage kostenfrei, 50 % Gebühr bis 4 Wochen vorher, danach Übertragung, 24-h-Regel
export const DEFAULT_POLICY: CancellationPolicy = {
  free: { enabled: true, afterPurchase: { value: 14, unit: 'Days' }, beforeEvent: null },
  fee: { enabled: true, afterPurchase: null, beforeEvent: { value: 4, unit: 'Weeks' } },
  transfer: { enabled: true, afterPurchase: null, beforeEvent: null },
  feeType: 'Percent',
  feeValue: 50,
  shortNoticeGrace: true,
  transferNeedsApproval: false,
}

export function parsePolicy(json: string | null | undefined): CancellationPolicy | null {
  if (!json) return null
  try { return normalizePolicy(JSON.parse(json)) } catch { return null }
}

// Vom Server kommen evtl. fehlende Felder (alte Daten): auffüllen
export function normalizePolicy(p: Partial<CancellationPolicy> | null | undefined): CancellationPolicy | null {
  if (!p) return null
  const stage = (s?: Partial<CancellationStage>): CancellationStage =>
    ({ enabled: !!s?.enabled, afterPurchase: s?.afterPurchase ?? null, beforeEvent: s?.beforeEvent ?? null })
  return {
    free: stage(p.free), fee: stage(p.fee), transfer: stage(p.transfer),
    feeType: p.feeType === 'Fixed' ? 'Fixed' : 'Percent', feeValue: Number(p.feeValue ?? 0), shortNoticeGrace: !!p.shortNoticeGrace,
    transferNeedsApproval: !!p.transferNeedsApproval,
  }
}

function shift(day: Date, limit: CancellationLimit, sign: 1 | -1): Date {
  const d = new Date(day.getFullYear(), day.getMonth(), day.getDate())
  if (limit.unit === 'Months') {
    const target = new Date(d.getFullYear(), d.getMonth() + sign * limit.value, 1)
    const lastOfMonth = new Date(target.getFullYear(), target.getMonth() + 1, 0).getDate()
    return new Date(target.getFullYear(), target.getMonth(), Math.min(d.getDate(), lastOfMonth))
  }
  d.setDate(d.getDate() + sign * (limit.unit === 'Weeks' ? 7 : 1) * limit.value)
  return d
}
const endOfDay = (day: Date) => new Date(day.getFullYear(), day.getMonth(), day.getDate() + 1)
const min = (a: Date, b: Date) => a < b ? a : b
const max = (a: Date, b: Date) => a > b ? a : b

export interface ExampleWindow { phase: CancellationPhase; start: Date; end: Date }

// Stufen eines Beispiel-Tickets (Ortszeit des Browsers), nur Stufen mit Dauer
export function computeWindows(policy: CancellationPolicy, purchase: Date, eventStart: Date): ExampleWindow[] {
  const end = (stage: CancellationStage, previous: Date) => {
    if (!stage.enabled) return previous
    let e = eventStart
    if (stage.afterPurchase) e = min(e, endOfDay(shift(purchase, stage.afterPurchase, 1)))
    if (stage.beforeEvent) e = min(e, endOfDay(shift(eventStart, stage.beforeEvent, -1)))
    return max(e, previous)
  }
  let freeEnd = end(policy.free, purchase)
  if (policy.shortNoticeGrace)
    freeEnd = max(freeEnd, min(new Date(purchase.getTime() + 24 * 3600_000), max(eventStart, purchase)))
  const feeEnd = end(policy.fee, freeEnd)
  const transferEnd = end(policy.transfer, feeEnd)
  return ([['Free', purchase, freeEnd], ['Fee', freeEnd, feeEnd], ['Transfer', feeEnd, transferEnd]] as [CancellationPhase, Date, Date][])
    .filter(([, s, e]) => e > s).map(([phase, start, e]) => ({ phase, start, end: e }))
}

// Anzeige "bis einschließlich 15.03." bzw. "bis 15.03., 18:00" (Stufen enden meist um Mitternacht)
export function formatUntil(end: Date, language: string): string {
  const lang = localeOf(language)
  const midnight = end.getHours() === 0 && end.getMinutes() === 0
  const day = midnight ? new Date(end.getTime() - 60_000) : end
  const date = day.toLocaleDateString(lang, { day: '2-digit', month: '2-digit', year: 'numeric' })
  return midnight ? date : `${date}, ${end.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })}`
}

// Anzeige "ab 19.03." bzw. "ab 18.03., 18:00" für den Beginn nach einer Stufe: endet sie um Mitternacht, ist das schon der
// Folgetag (die Stufe lief den ganzen Vortag)
export function formatFrom(end: Date, language: string): string {
  const lang = localeOf(language)
  const midnight = end.getHours() === 0 && end.getMinutes() === 0
  const date = end.toLocaleDateString(lang, { day: '2-digit', month: '2-digit', year: 'numeric' })
  return midnight ? date : `${date}, ${end.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })}`
}

export const money = (v: number, lang: string) => v.toLocaleString(localeOf(lang), { style: 'currency', currency: 'EUR' })

// Gebühr als Text: "50 %" bzw. "30,00 €"
export function feeText(policy: Pick<CancellationPolicy, 'feeType' | 'feeValue'>, language: string): string {
  const lang = localeOf(language)
  return policy.feeType === 'Percent'
    ? `${policy.feeValue.toLocaleString(lang)} %`
    : policy.feeValue.toLocaleString(lang, { style: 'currency', currency: 'EUR' })
}
